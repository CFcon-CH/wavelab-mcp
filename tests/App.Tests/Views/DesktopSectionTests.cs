using Avalonia.Threading;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Tests.Clients;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class DesktopSectionTests : IDisposable
{
    private readonly ClientFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Fact]
    public Task TheUserInstallsAndRemovesAndTheDialogOnlyRecordsIt() => HeadlessApp.RunAsync(() =>
    {
        var dialog = Open();
        string texts = string.Join('\n', HeadlessApp.TextsOf(dialog));
        Assert.Contains(Path.Combine(fixture.Place.Data, "WaveLabMcpBridge.mcpb"), texts, StringComparison.Ordinal);
        Assert.Contains($"Sie startet: {ClientFixture.Adapter}", texts, StringComparison.Ordinal);

        Assert.Contains("beide Fragen", ClientsDialogTests.After(dialog, ClientTexts.DesktopPrepare), StringComparison.Ordinal);
        Assert.Empty(fixture.Opened);
        ClientsDialogTests.Choose(dialog, 0, 3);
        Assert.StartsWith("Claude Desktop: „WaveLab MCP ", ClientsDialogTests.After(dialog, ClientTexts.DesktopPrepare), StringComparison.Ordinal);
        Assert.Single(fixture.Opened);
        Assert.Contains("kann die Herkunft nicht bestätigen", ClientsDialogTests.After(dialog, ClientTexts.DesktopOrigin), StringComparison.Ordinal);
        Assert.Contains("ist festgehalten", ClientsDialogTests.After(dialog, ClientTexts.DesktopInstalled), StringComparison.Ordinal);
        Assert.Contains("Von der Bridge stammt", ClientsDialogTests.After(dialog, ClientTexts.DesktopOrigin), StringComparison.Ordinal);

        // The answers from before the installation do not count any more.
        Assert.Contains("beide Fragen", ClientsDialogTests.After(dialog, ClientTexts.DesktopRemoved), StringComparison.Ordinal);
        ClientsDialogTests.Choose(dialog, 1, 3);
        Assert.Contains("bis WaveLab dort sicher weg ist", ClientsDialogTests.After(dialog, ClientTexts.DesktopRemoved), StringComparison.Ordinal);
        ClientsDialogTests.Choose(dialog, 0, 3);
        Assert.StartsWith("Claude Desktop: Der Eintrag ist entfernt.", ClientsDialogTests.After(dialog, ClientTexts.DesktopRemoved), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(fixture.Place.Data));
        Assert.Empty(fixture.Calls);
    });

    [Fact]
    public Task TheCheckNeedsAnExtension() => HeadlessApp.RunAsync(() =>
        Assert.StartsWith("Es gibt keine lesbare Erweiterung für den installierten Adapter.", ClientsDialogTests.After(Open(), ClientTexts.DesktopCheck), StringComparison.Ordinal));

    [Fact]
    public Task TheDialogStaysWhileTheExtensionIsPrepared() => HeadlessApp.RunAsync(() =>
    {
        using var opening = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        fixture.Opening = _ =>
        {
            opening.Set();
            end.Wait(TimeSpan.FromSeconds(30));
        };
        var dialog = Open();
        ClientsDialogTests.Choose(dialog, 0, 3);
        HeadlessApp.Click(dialog, ClientTexts.DesktopPrepare);
        Assert.True(opening.Wait(TimeSpan.FromSeconds(30)));

        HeadlessApp.Click(dialog, ClientTexts.Close);
        Dispatcher.UIThread.RunJobs();

        Assert.True(dialog.IsVisible);
        Assert.False(HeadlessApp.ButtonOf(dialog, ClientTexts.DesktopInstalled).IsEffectivelyEnabled);
        end.Set();
        ClientsDialogTests.ResultOf(dialog);
        HeadlessApp.Click(dialog, ClientTexts.Close);
        Assert.False(dialog.IsVisible);
    });

    private ClientsDialog Open()
    {
        var dialog = new ClientsDialog(new ClientSetup(fixture.Place));
        dialog.Show();
        ClientsDialogTests.ChooseWay(dialog, ClientTexts.ChooseDesktop);
        return dialog;
    }
}
