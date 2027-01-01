using System.Diagnostics;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.App.Tests.Loudness;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class FolderSectionTests : IDisposable
{
    private readonly FolderFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Fact]
    public Task WithoutAFolderChoiceTheWindowDoesNotMentionMeasuring() => HeadlessApp.RunAsync(() =>
        Assert.DoesNotContain(FolderTexts.Title, HeadlessApp.TextsOf(Open(new FakeBridgeHost(), null))));

    [Fact]
    public Task AFolderIsChosenShownAndTurnedOffAgain() => HeadlessApp.RunAsync(() =>
    {
        var folders = fixture.Start();
        var window = Open(new FakeBridgeHost(), folders);
        string[] before = HeadlessApp.TextsOf(window);
        Assert.Contains(FolderTexts.Title, before);
        Assert.Contains("Ausgeschaltet. Es ist kein Ordner gewählt.", before);
        Assert.Contains(before, text => text.Contains("Unterordnern", StringComparison.Ordinal)
            && text.Contains("nur lokale Ordner", StringComparison.Ordinal) && text.Contains("liest nur", StringComparison.Ordinal));
        Assert.False(HeadlessApp.ButtonOf(window, FolderTexts.TurnOff).IsEffectivelyEnabled);

        Pick(window, FolderFixture.Music);
        Assert.Contains(@"Eingeschaltet: D:\Musik\Master", HeadlessApp.TextsOf(window));
        Assert.True(HeadlessApp.ButtonOf(window, FolderTexts.TurnOff).IsEffectivelyEnabled);

        // Giving up changes nothing.
        Pick(window, null);
        Assert.Contains(@"Eingeschaltet: D:\Musik\Master", HeadlessApp.TextsOf(window));

        After(window, FolderTexts.TurnOff);
        Assert.Equal(before, HeadlessApp.TextsOf(window));
        Assert.Null(folders.Current);
    });

    [Theory]
    [InlineData(FolderChoiceFailure.Network, "NAS oder Netzlaufwerk gehen nicht. Bitte die Datei auf eine lokale Platte kopieren")]
    [InlineData(FolderChoiceFailure.WholeDrive, "Ein ganzes Laufwerk geht nicht.")]
    [InlineData(FolderChoiceFailure.Unusable, "Netzlaufwerke jeder Art")]
    public Task ARefusalNamesItsReasonAndTheFolderStays(FolderChoiceFailure failure, string reason) => HeadlessApp.RunAsync(() =>
    {
        var window = Open(new FakeBridgeHost(), fixture.Start());
        Pick(window, FolderFixture.Music);
        fixture.Refusal = failure;

        Pick(window, FolderFixture.Voices);

        string[] texts = HeadlessApp.TextsOf(window);
        string note = Assert.Single(texts, text => text.Contains(reason, StringComparison.Ordinal));
        Assert.EndsWith("Die bisherige Einstellung bleibt.", note, StringComparison.Ordinal);
        Assert.Contains(@"Eingeschaltet: D:\Musik\Master", texts);

        fixture.Refusal = null;
        Pick(window, FolderFixture.Voices);
        Assert.DoesNotContain(note, HeadlessApp.TextsOf(window));
    });

    [Fact]
    public Task AFailedSaveIsSaid() => HeadlessApp.RunAsync(() =>
    {
        Directory.CreateDirectory(fixture.Store);
        var window = Open(new FakeBridgeHost(), fixture.Start());

        Pick(window, FolderFixture.Music);

        Assert.Contains(@"Eingeschaltet: D:\Musik\Master", HeadlessApp.TextsOf(window));
        Assert.Contains(FolderTexts.Unsaved, HeadlessApp.TextsOf(window));
    });

    [Fact]
    public Task AFailedDeletionIsSaidAndCanBeRepeated() => HeadlessApp.RunAsync(() =>
    {
        var window = Open(new FakeBridgeHost(), fixture.Start());
        Pick(window, FolderFixture.Music);
        fixture.DenyAccess();

        After(window, FolderTexts.TurnOff);

        Assert.Contains(FolderTexts.Off, HeadlessApp.TextsOf(window));
        Assert.Contains(FolderTexts.Unsaved, HeadlessApp.TextsOf(window));
        Assert.Contains(FolderTexts.UnusableStore, HeadlessApp.TextsOf(Open(new FakeBridgeHost(), fixture.Start())));

        fixture.AllowAccess();
        After(window, FolderTexts.TurnOff);

        Assert.Contains(FolderTexts.Off, HeadlessApp.TextsOf(window));
        Assert.DoesNotContain(FolderTexts.Unsaved, HeadlessApp.TextsOf(window));
        Assert.False(HeadlessApp.ButtonOf(window, FolderTexts.TurnOff).IsEffectivelyEnabled);
        Assert.False(File.Exists(fixture.Store));
    });

    [Fact]
    public Task AStoredFolderThatIsGoneIsSaidAndCanBeForgotten() => HeadlessApp.RunAsync(() =>
    {
        fixture.Start().Choose(FolderFixture.Music);
        fixture.Refusal = FolderChoiceFailure.Unusable;
        var window = Open(new FakeBridgeHost(), fixture.Start());
        Assert.Contains(FolderTexts.UnusableStore, HeadlessApp.TextsOf(window));

        After(window, FolderTexts.TurnOff);

        Assert.Contains(FolderTexts.Off, HeadlessApp.TextsOf(window));
        Assert.False(File.Exists(fixture.Store));
    });

    /// <summary>A session without a screen has no dialog and answers like a user who gives up.</summary>
    [Fact]
    public Task TheWindowAsksTheSystemForAFolder() => HeadlessApp.RunAsync(() =>
    {
        var window = Open(new FakeBridgeHost(), fixture.Start());

        After(window, FolderTexts.Choose);

        Assert.Contains(FolderTexts.Off, HeadlessApp.TextsOf(window));
        string folder = Path.GetDirectoryName(Path.GetDirectoryName(fixture.Store))!;
        var picked = window.StorageProvider.TryGetFolderFromPathAsync(folder);
        Assert.True(picked.IsCompletedSuccessfully);
        Assert.Equal(folder, FolderSection.PathOf([picked.Result!]));
    });

    internal static MainWindow Open(IBridgeHost host, FolderChoice? folders)
    {
        var window = new MainWindow(host, AppIcon.ForThisComputer(permitted: false), () => { }, folders: folders);
        window.Show(WindowContent.From(host.Read(), TimeZoneInfo.Utc));
        window.Show();
        return window;
    }

    internal static void Pick(MainWindow window, string? path)
    {
        window.PickFolder = () => Task.FromResult(path);
        After(window, FolderTexts.Choose);
    }

    /// <summary>Clicks and waits for the end of the step.</summary>
    internal static void After(MainWindow window, string button)
    {
        HeadlessApp.Click(window, button);
        var section = window.GetLogicalDescendants().OfType<FolderSection>().Single();
        var waited = Stopwatch.StartNew();
        while (!section.IsEnabled)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30));
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
