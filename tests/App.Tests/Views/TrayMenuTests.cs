using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class TrayMenuTests
{
    [Fact]
    public Task ShowsTheStateAsTextAndOffersOpenAndQuit() => HeadlessApp.RunAsync(() =>
    {
        var used = new List<string>();
        var tray = new TrayMenu(AppIcon.ForThisComputer(permitted: false), () => used.Add("open"), () => used.Add("quit"));

        tray.Show(WindowContent.From(FakeBridgeHost.CreateUnresolved(), TimeZoneInfo.Utc));

        const string State = "Gesperrt: ein Auftrag ist ungeklärt, 1 Client";
        Assert.False(TrayActions.ItemOf(tray.Icon, State).IsEnabled);
        Assert.Equal($"WaveLab MCP Bridge: {State}", tray.Icon.ToolTipText);
        TrayActions.Click(tray.Icon, AppTexts.OpenWindow);
        TrayActions.Click(tray.Icon, AppTexts.Quit);
        Assert.Equal(["open", "quit"], used);
    });

    [Fact]
    public void SurroundingsCheckKnowsTheNameOfThisProgram()
    {
        Assert.Equal(SurroundingsCheck.BridgeProcess, typeof(TrayMenu).Assembly.GetName().Name);
    }
}
