using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class TrayMenuTests
{
    [Fact]
    public Task ShowsTheSnapshotAsTextAndOffersOpenAndQuit() => HeadlessApp.RunAsync(() =>
    {
        var used = new List<string>();
        var tray = new TrayMenu(AppIcon.ForThisComputer(permitted: false), () => used.Add("open"), () => used.Add("quit"));

        tray.Show(WindowContent.From(FakeBridgeHost.CreateUnresolved(), TimeZoneInfo.Utc));

        const string State = "Gesperrt: ein Auftrag ist ungeklärt, 1 Client";
        Assert.False(TrayActions.ItemOf(tray.Icon, State).IsEnabled);
        Assert.Equal(
        [
            State,
            "Bridge: 0.1.0",
            "Für WaveLab: Version 13",
            "Offener Vorgang",
            "    Unklar: Lesender Auftrag, 14:07",
            "    Der Ausgang ist unbekannt. Der Auftrag wird nicht",
            "    wiederholt. Den Stand zeigt die Bridge-App.",
            "    outcome__unknown",
            "Warteschlange: angehalten",
            "-",
            AppTexts.OpenWindow,
            AppTexts.Quit,
        ], TrayActions.TextsOf(tray.Icon));
        Assert.Equal($"WaveLab MCP Bridge: {State}", tray.Icon.ToolTipText);
        TrayActions.Click(tray.Icon, AppTexts.OpenWindow);
        TrayActions.Click(tray.Icon, AppTexts.Quit);
        Assert.Equal(["open", "quit"], used);
    });

    [Fact]
    public Task FollowsTheQueueTheResultsAndTheLastFailure() => HeadlessApp.RunAsync(() =>
    {
        var now = FakeBridgeHost.Now;
        var tray = new TrayMenu(AppIcon.ForThisComputer(permitted: false), () => { }, () => { });
        var queue = new QueueView(4, new RunningOrderView("montage_overview", now.AddSeconds(-3)),
            [new WaitingOrderView("list_clips", now.AddSeconds(17))], [new DetachedOrderView("list_clips", ErrorCode.PayloadTooLarge, now)]);

        tray.Show(WindowContent.From(FakeBridgeHost.Create(SessionState.Busy, queue: queue) with
        {
            LastFailure = new LastFailure(ErrorCode.QueueFull, now),
        }, TimeZoneInfo.Utc));

        Assert.Equal(
        [
            "Ein Auftrag läuft, Keine",
            "Bridge: 0.1.0",
            "WaveLab: Version 13",
            "Warteschlange: 1 von 4 Plätzen belegt",
            "    Läuft: Montage lesen, seit 3 s",
            "    Wartet: Clips lesen, noch 17 s",
            "Ergebnisse getrennter Clients",
            "    Fehler: Clips lesen (payload__too__large), 14:07",
            "Letzter Fehler: 14:07",
            "    Alle Warteplätze sind belegt. Der Auftrag wurde nicht",
            "    angenommen.",
            "    queue__full",
            "-",
            AppTexts.OpenWindow,
            AppTexts.Quit,
        ], TrayActions.TextsOf(tray.Icon));

        tray.Show(WindowContent.From(FakeBridgeHost.Create(), TimeZoneInfo.Utc));

        Assert.Equal(
        [
            "Nicht mit WaveLab verbunden, Keine",
            "Bridge: 0.1.0",
            "Für WaveLab: Version 13",
            "Warteschlange: 0 von 4 Plätzen belegt",
            "-",
            AppTexts.OpenWindow,
            AppTexts.Quit,
        ], TrayActions.TextsOf(tray.Icon));
    });

    [Fact]
    public void SurroundingsCheckKnowsTheNameOfThisProgram()
    {
        Assert.Equal(SurroundingsCheck.BridgeProcess, typeof(TrayMenu).Assembly.GetName().Name);
    }
}
