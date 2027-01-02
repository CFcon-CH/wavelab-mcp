using Avalonia.Threading;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class MainWindowTests
{
    private readonly FakeBridgeHost host = new();
    private int quits;

    [Fact]
    public Task ShowsStateFactsAndTheNoticeAboutSteinberg() => HeadlessApp.RunAsync(() =>
    {
        var texts = HeadlessApp.TextsOf(Open(FakeBridgeHost.Create()));

        AssertShown(texts,
        [
            "Nicht mit WaveLab verbunden", "Keine", "Version 13", "0.1.0", "127.0.0.1:7730", "Keine Aufträge.",
            "Kein Produkt von Steinberg.", "Das Schliessen des Fensters beendet die laufende Bridge nicht.",
        ]);
        Assert.DoesNotContain(AppTexts.Detached, texts);
        Assert.DoesNotContain(AppTexts.LastFailure, texts);
        Assert.DoesNotContain(AppTexts.OpenOrder, texts);
    });

    [Fact]
    public Task UnqualifiedBuildDisablesOpeningWaveLab() => HeadlessApp.RunAsync(() =>
    {
        var window = Open(FakeBridgeHost.Create());
        Assert.False(HeadlessApp.ButtonOf(window, "WaveLab öffnen").IsEnabled);
        Assert.Contains("WaveLab ist in dieser Fassung noch nicht erreichbar.", HeadlessApp.TextsOf(window));
    });

    [Theory]
    [InlineData(WaveLabOpening.CanOpen, true, null)]
    [InlineData(WaveLabOpening.Starting, false, "WaveLab wird geöffnet …")]
    [InlineData(WaveLabOpening.Connected, false, "WaveLab ist verbunden.")]
    [InlineData(WaveLabOpening.ConnectedHidden, false, "WaveLab läuft, aber kein Hauptfenster ist sichtbar. Kein weiterer Start möglich.")]
    [InlineData(WaveLabOpening.Closed, true, "WaveLab ist geschlossen")]
    [InlineData(WaveLabOpening.RestartRequired, false, "WaveLab beendet – Bridge neu starten")]
    [InlineData(WaveLabOpening.ReleaseUnconfirmed, false, "Freigabe unbestätigt")]
    [InlineData(WaveLabOpening.Blocked, false, "WaveLab kann zurzeit nicht geöffnet werden.")]
    [InlineData(WaveLabOpening.Unknown, false, "WaveLab-Zustand unklar – kein weiterer Start.")]
    public Task ShowsTheOpeningState(WaveLabOpening opening, bool enabled, string? message) => HeadlessApp.RunAsync(() =>
    {
        var window = Open(FakeBridgeHost.Create() with { WaveLabOpening = opening });
        Assert.Equal(enabled, HeadlessApp.ButtonOf(window, "WaveLab öffnen").IsEnabled);
        var texts = HeadlessApp.TextsOf(window);
        Assert.DoesNotContain("WaveLab ist in dieser Fassung noch nicht erreichbar.", texts);
        if (message is not null)
            Assert.Contains(message, texts);
        if (opening == WaveLabOpening.ReleaseUnconfirmed)
            Assert.Contains("Bitte die Bridge beenden und neu starten.", texts);
    });

    [Theory]
    [InlineData(WaveLabOpening.CanOpen, WaveLabOpening.Closed, "WaveLab ist geschlossen", true)]
    [InlineData(WaveLabOpening.Closed, WaveLabOpening.RestartRequired, "WaveLab beendet – Bridge neu starten", false)]
    public Task OpeningUsesTheHostOnceAndRefreshesWithoutRetry(WaveLabOpening opening, WaveLabOpening result, string message, bool enabled) => HeadlessApp.RunAsync(async () =>
    {
        var pending = new TaskCompletionSource();
        host.OpenRequest = pending.Task;
        host.Snapshot = FakeBridgeHost.Create() with { WaveLabOpening = opening };
        var window = Open(host.Snapshot);
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        HeadlessApp.Click(window, "WaveLab öffnen");
        window.Show(Content(host.Snapshot)); // A stale poll must not re-enable the button.
        Assert.False(HeadlessApp.ButtonOf(window, "WaveLab öffnen").IsEnabled);
        HeadlessApp.Click(window, "WaveLab öffnen");
        Assert.Equal(1, host.OpenRequests);

        window.Rendered += _ => rendered.TrySetResult();
        host.Snapshot = host.Snapshot with { WaveLabOpening = result };
        pending.SetResult();
        await rendered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Contains(message, HeadlessApp.TextsOf(window));
        Assert.Equal(enabled, HeadlessApp.ButtonOf(window, "WaveLab öffnen").IsEnabled);
        Assert.Equal(1, host.OpenRequests);
    });

    [Fact]
    public Task ClientsAreOfferedOnlyWithASetup() => HeadlessApp.RunAsync(() =>
        Assert.False(HeadlessApp.ButtonOf(Open(FakeBridgeHost.Create()), ClientTexts.Title).IsVisible));

    [Fact]
    public Task OptionalPartsAppearAndDisappear() => HeadlessApp.RunAsync(() =>
    {
        var queue = new QueueView(4, new RunningOrderView("list_clips", FakeBridgeHost.Now), [],
            [new DetachedOrderView("montage_overview", null, FakeBridgeHost.Now)]);
        var window = Open(FakeBridgeHost.CreateUnresolved() with
        {
            Queue = queue,
            LastFailure = new LastFailure(ErrorCode.QueueFull, FakeBridgeHost.Now),
        });

        AssertShown(HeadlessApp.TextsOf(window),
        [
            AppTexts.OpenOrder, "Lesender Auftrag", "outcome_unknown", "Clips lesen", AppTexts.Detached, "Montage lesen", "queue_full",
        ]);
        window.Show(Content(FakeBridgeHost.Create()));
        Assert.DoesNotContain("Clips lesen", HeadlessApp.TextsOf(window));
        Assert.DoesNotContain("outcome_unknown", HeadlessApp.TextsOf(window));
    });

    [Fact]
    public Task CheckBlockAsksTheHostOnceAndShowsTheAnswer() => HeadlessApp.RunAsync(() =>
    {
        var window = Open(FakeBridgeHost.CreateUnresolved());

        HeadlessApp.Click(window, AppTexts.CheckBlock);

        Assert.Equal(1, host.Checks);
        Assert.Contains("Abgleich noch nicht verfügbar. Die Sperre bleibt bestehen.", HeadlessApp.TextsOf(window));
        Assert.True(HeadlessApp.ButtonOf(window, AppTexts.CheckBlock).IsEnabled);
    });

    [Fact]
    public Task ARunningCheckIsAnnouncedAndCannotBeStartedTwice() => HeadlessApp.RunAsync(() =>
    {
        var pending = new TaskCompletionSource();
        (host.CheckRequest, host.Check) = (pending.Task, BlockCheck.WaveLabRunning);
        var window = Open(FakeBridgeHost.CreateUnresolved());

        HeadlessApp.Click(window, AppTexts.CheckBlock);

        Assert.Contains(AppTexts.CheckingBlock, HeadlessApp.TextsOf(window));
        Assert.False(HeadlessApp.ButtonOf(window, AppTexts.CheckBlock).IsEnabled);
        pending.SetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(AppTexts.Describe(BlockCheck.WaveLabRunning), HeadlessApp.TextsOf(window));
        Assert.True(HeadlessApp.ButtonOf(window, AppTexts.CheckBlock).IsEnabled);
        Assert.Equal(1, host.Checks);
    });

    [Fact]
    public Task ReadingIsOfferedOnlyIfTheHostOffersIt() => HeadlessApp.RunAsync(() =>
    {
        var window = Open(FakeBridgeHost.Create());
        Assert.False(HeadlessApp.ButtonOf(window, AppTexts.SetUpReading).IsVisible);

        window.Show(Content(FakeBridgeHost.Create() with { OffersReading = true }));

        Assert.True(HeadlessApp.ButtonOf(window, AppTexts.SetUpReading).IsVisible);
    });

    [Fact]
    public Task ClosingHidesARunningBridgeAndReopenShowsItAgain() => HeadlessApp.RunAsync(() =>
    {
        var window = Open(FakeBridgeHost.Create());

        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((false, 0), (window.IsVisible, quits));
        window.Reopen();
        Assert.True(window.IsVisible);
        HeadlessApp.Click(window, AppTexts.Quit);
        Assert.Equal(1, quits);
    });

    [Fact]
    public Task ClosingEndsTheAppIfTheBridgeDidNotStart() => HeadlessApp.RunAsync(() =>
    {
        var window = Open(FakeBridgeHost.Create() with { Listening = false, StartError = ErrorCode.PortInUse });

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, quits);
    });

    private static void AssertShown(string[] texts, string[] expected) => Assert.All(expected, text => Assert.Contains(text, texts));

    private static WindowContent Content(BridgeSnapshot snapshot) => WindowContent.From(snapshot, TimeZoneInfo.Utc);

    private MainWindow Open(BridgeSnapshot snapshot)
    {
        var window = new MainWindow(host, AppIcon.ForThisComputer(permitted: false), () => quits++);
        window.Show(Content(snapshot));
        window.Show();
        return window;
    }
}
