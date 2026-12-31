using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class ReadConfirmationDialogTests
{
    private readonly FakeBridgeHost host = new();

    [Fact]
    public Task AllowsOnlyAfterTheTickAndNamesEveryRisk() => HeadlessApp.RunAsync(() =>
    {
        var (window, dialog) = Ask();
        var texts = HeadlessApp.TextsOf(dialog);
        Assert.All(AppTexts.ConfirmRisks, risk => Assert.Contains(texts, text => text.EndsWith(risk, StringComparison.Ordinal)));
        Assert.Equal("WaveLab MCP Bridge", dialog.Title);
        var allow = HeadlessApp.ButtonOf(dialog, AppTexts.ConfirmAllow);
        var tick = dialog.GetLogicalDescendants().OfType<CheckBox>().Single();
        Assert.False(allow.IsEnabled);
        tick.IsChecked = true;
        Assert.True(allow.IsEnabled);
        tick.IsChecked = false;
        Assert.False(allow.IsEnabled);
        tick.IsChecked = true;

        HeadlessApp.Click(dialog, AppTexts.ConfirmAllow);

        AssertAnswer(true, "Das Lesen ist erlaubt. Es gilt, sobald die Bridge neu gestartet ist.", window);
    });

    [Fact]
    public Task CancelMeansNo() => HeadlessApp.RunAsync(() =>
    {
        var (window, dialog) = Ask();

        HeadlessApp.Click(dialog, AppTexts.Cancel);

        AssertAnswer(false, "Abgebrochen. Es wurde nichts geändert.", window);
    });

    [Fact]
    public Task ClosingMeansNo() => HeadlessApp.RunAsync(() =>
    {
        var (window, dialog) = Ask();

        dialog.Close();

        AssertAnswer(false, "Abgebrochen. Es wurde nichts geändert.", window);
    });

    private (MainWindow Window, Window Dialog) Ask()
    {
        var window = new MainWindow(host, AppIcon.ForThisComputer(permitted: false), () => { });
        window.Show(WindowContent.From(FakeBridgeHost.Create() with { OffersReading = true }, TimeZoneInfo.Utc));
        window.Show();
        HeadlessApp.Click(window, AppTexts.SetUpReading);
        return (window, Assert.Single(window.OwnedWindows));
    }

    private void AssertAnswer(bool confirmed, string text, MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(confirmed, host.Confirmed);
        Assert.Contains(text, HeadlessApp.TextsOf(window));
        Assert.True(HeadlessApp.ButtonOf(window, AppTexts.SetUpReading).IsEnabled);
    }
}
