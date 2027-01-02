using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class BridgeQuitTests
{
    private const string Background = "Im Hintergrund weiterlaufen";
    private const string Back = "Zurück";
    private const string Emergency = "Trotzdem beenden";
    private const string Explanation = "WaveLab ist über die Bridge geöffnet. Damit es sich nicht schliesst, läuft die Bridge im Hintergrund weiter. " +
        "Schliesse zuerst WaveLab, wenn du die Bridge beenden willst.";
    private const string Warning = "Wenn du die Bridge trotzdem beendest, kann sich WaveLab schliessen.";
    private readonly FakeBridgeHost host = new();
    private int quits;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AllowedQuitDoesNotNeedADialog(bool fromTray) => HeadlessApp.RunAsync(() =>
    {
        var (window, tray) = Open();
        if (fromTray)
        {
            window.Close();
            Assert.Empty(host.QuitRequests);
            TrayActions.Click(tray.Icon, AppTexts.Quit);
        }
        else
            HeadlessApp.Click(window, AppTexts.Quit);

        Assert.Equal([false], host.QuitRequests);
        Assert.Equal(1, quits);
        Assert.Empty(window.OwnedWindows);
        Assert.Equal(!fromTray, window.IsVisible);
    });

    [Fact]
    public Task KeepRunningOffersOnlyBackgroundAndBack() => HeadlessApp.RunAsync(() =>
    {
        host.QuitDecision = WaveLabQuit.KeepRunning;
        var (window, tray) = Open();
        HeadlessApp.Click(window, AppTexts.Quit);
        var dialog = Assert.Single(window.OwnedWindows);
        Assert.Contains(Explanation, HeadlessApp.TextsOf(dialog));
        Assert.DoesNotContain(Warning, HeadlessApp.TextsOf(dialog));
        Assert.Equal([Back, Background], dialog.GetLogicalDescendants().OfType<Button>().Select(button => Assert.IsType<string>(button.Content)));
        Assert.True(HeadlessApp.ButtonOf(dialog, Background).IsDefault);
        Assert.True(HeadlessApp.ButtonOf(dialog, Back).IsCancel);

        TrayActions.Click(tray.Icon, AppTexts.Quit);
        Assert.Same(dialog, Assert.Single(window.OwnedWindows));
        HeadlessApp.Click(dialog, Background);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.IsVisible);
        Assert.Equal([false], host.QuitRequests);
        Assert.Equal(0, quits);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BackOrClosingReturnsWithoutQuitting(bool closeDialog) => HeadlessApp.RunAsync(() =>
    {
        host.QuitDecision = WaveLabQuit.KeepRunning;
        var (window, tray) = Open();
        if (closeDialog)
        {
            window.Hide();
            TrayActions.Click(tray.Icon, AppTexts.Quit);
        }
        else
            HeadlessApp.Click(window, AppTexts.Quit);
        Assert.True(window.IsVisible);
        var dialog = Assert.Single(window.OwnedWindows);
        if (closeDialog)
            dialog.Close();
        else
            HeadlessApp.Click(dialog, Back);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(!closeDialog, window.IsVisible);
        Assert.Equal([false], host.QuitRequests);
        Assert.Equal(0, quits);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task EmergencyExitRequiresFreshApprovalFromTheHost(bool approved) => HeadlessApp.RunAsync(() =>
    {
        host.QuitDecision = WaveLabQuit.OfferEmergencyExit;
        host.ForcedQuitDecision = approved ? WaveLabQuit.Allowed : WaveLabQuit.KeepRunning;
        var (window, tray) = Open();
        window.Hide();
        TrayActions.Click(tray.Icon, AppTexts.Quit);
        Assert.True(window.IsVisible);
        var dialog = Assert.Single(window.OwnedWindows);
        Assert.Contains(Warning, HeadlessApp.TextsOf(dialog));
        Assert.True(HeadlessApp.ButtonOf(dialog, Background).IsDefault);
        Assert.False(HeadlessApp.ButtonOf(dialog, Emergency).IsDefault);
        Assert.Equal([false], host.QuitRequests);
        Assert.Equal(0, quits);

        HeadlessApp.Click(dialog, Emergency);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([false, true], host.QuitRequests);
        Assert.Equal(approved ? 1 : 0, quits);
        Assert.Equal(approved, window.IsVisible);
    });

    [Fact]
    public Task BackRestoresAMinimizedOwner() => HeadlessApp.RunAsync(() =>
    {
        host.QuitDecision = WaveLabQuit.KeepRunning;
        var (window, tray) = Open();
        window.WindowState = WindowState.Minimized;
        TrayActions.Click(tray.Icon, AppTexts.Quit);
        Assert.Equal(WindowState.Normal, window.WindowState);
        HeadlessApp.Click(Assert.Single(window.OwnedWindows), Back);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(WindowState.Minimized, window.WindowState);
        Assert.Equal(0, quits);
    });

    private (MainWindow Window, TrayMenu Tray) Open()
    {
        var ui = new BridgeApp(host).CreateUi(AppIcon.ForThisComputer(permitted: false), () => quits++);
        ui.Window.Show(WindowContent.From(host.Snapshot, TimeZoneInfo.Utc));
        ui.Window.Show();
        return ui;
    }
}
