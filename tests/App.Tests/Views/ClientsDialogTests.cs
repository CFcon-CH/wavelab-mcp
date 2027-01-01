using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Tests.Clients;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class ClientsDialogTests : IDisposable
{
    private readonly ClientFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Fact]
    public Task TheWindowOpensTheDialogAndItShowsEveryChangeFirst() => HeadlessApp.RunAsync(() =>
    {
        var window = new MainWindow(new FakeBridgeHost(), AppIcon.ForThisComputer(permitted: false), () => { }, new ClientSetup(fixture.Place));
        window.Show(WindowContent.From(FakeBridgeHost.Create(), TimeZoneInfo.Utc));
        window.Show();

        HeadlessApp.Click(window, ClientTexts.Title);

        var dialog = Assert.Single(window.OwnedWindows);
        string texts = string.Join('\n', HeadlessApp.TextsOf(dialog));
        Assert.Contains($"claude mcp add --scope user wavelab -- \"{ClientFixture.Adapter}\"", texts, StringComparison.Ordinal);
        Assert.Contains($"codex mcp add wavelab -- \"{ClientFixture.Adapter}\"", texts, StringComparison.Ordinal);
        Assert.Contains(fixture.ClaudeSettings, texts, StringComparison.Ordinal);
        Assert.Contains(fixture.CodexSettings, texts, StringComparison.Ordinal);
        Assert.DoesNotContain(OptionsOf(dialog), option => option.IsChecked == true);
        HeadlessApp.Click(dialog, ClientTexts.Close);
        Assert.Empty(window.OwnedWindows);
        Assert.Empty(fixture.Calls);
    });

    [Fact]
    public Task ClaudeCodeNeedsAFreshLookIntoClaudeDesktopEveryTime() => HeadlessApp.RunAsync(() =>
    {
        var dialog = Open();
        Assert.Contains("beide Fragen", After(dialog, "Bei Claude Code eintragen"), StringComparison.Ordinal);
        Choose(dialog, 0);
        Assert.Contains("beide Fragen", After(dialog, "Bei Claude Code eintragen"), StringComparison.Ordinal);
        Choose(dialog, 0, 4);
        Assert.Contains("steht schon in Claude Desktop", After(dialog, "Bei Claude Code eintragen"), StringComparison.Ordinal);
        Choose(dialog, 2, 3);
        Assert.Contains("Ohne sicheren Blick", After(dialog, "Bei Claude Code eintragen"), StringComparison.Ordinal);
        Assert.Empty(fixture.Calls);

        Choose(dialog, 0, 3);
        Assert.StartsWith("Claude Code: WaveLab ist eingetragen.", After(dialog, "Bei Claude Code eintragen"), StringComparison.Ordinal);
        Assert.DoesNotContain(OptionsOf(dialog), option => option.IsChecked == true);
        Assert.StartsWith("Claude Code: Der Eintrag ist entfernt.", After(dialog, "Bei Claude Code entfernen"), StringComparison.Ordinal);
    });

    [Fact]
    public Task WithoutClaudeDesktopThereIsNothingToLookAt() => HeadlessApp.RunAsync(() =>
    {
        var dialog = Open();
        var notInstalled = dialog.GetLogicalDescendants().OfType<CheckBox>().Single();

        notInstalled.IsChecked = true;
        Assert.DoesNotContain(OptionsOf(dialog), option => option.IsEffectivelyEnabled);
        Assert.StartsWith("Claude Code: WaveLab ist eingetragen.", After(dialog, "Bei Claude Code eintragen"), StringComparison.Ordinal);

        Assert.False(notInstalled.IsChecked);
        Assert.All(OptionsOf(dialog), option => Assert.True(option.IsEffectivelyEnabled));
    });

    [Fact]
    public Task CodexAndTheCheckReportTheirResult() => HeadlessApp.RunAsync(() =>
    {
        var dialog = Open();
        fixture.Answer = CodexRecordings.Play(CodexRecordings.Removed["unchanged"], fixture);

        Assert.StartsWith("Codex: WaveLab ist eingetragen.", After(dialog, "Bei Codex eintragen"), StringComparison.Ordinal);
        Assert.StartsWith("Codex: Der Eintrag ist entfernt.", After(dialog, "Bei Codex entfernen"), StringComparison.Ordinal);
        Assert.StartsWith("Der Adapter antwortet nicht.", After(dialog, ClientTexts.Check), StringComparison.Ordinal);
    });

    private static RadioButton[] OptionsOf(Window dialog) => [.. dialog.GetLogicalDescendants().OfType<RadioButton>()];

    /// <summary>Three options per list: absent, present, unsure.</summary>
    private static void Choose(Window dialog, params int[] chosen)
    {
        foreach (int index in chosen)
            OptionsOf(dialog)[index].IsChecked = true;
    }

    /// <summary>Clicks, waits for the end of the step and returns its result.</summary>
    private static string After(Window dialog, string button)
    {
        var result = dialog.GetLogicalDescendants().OfType<TextBlock>().Single(text => text.Name == "result");
        HeadlessApp.Click(dialog, button);
        Assert.Equal(ClientTexts.Working, result.Text);
        Assert.False(HeadlessApp.ButtonOf(dialog, button).IsEffectivelyEnabled);
        var waited = Stopwatch.StartNew();
        while (result.Text == ClientTexts.Working)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30));
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(HeadlessApp.ButtonOf(dialog, button).IsEffectivelyEnabled);
        return result.Text!;
    }

    private ClientsDialog Open()
    {
        var dialog = new ClientsDialog(new ClientSetup(fixture.Place));
        dialog.Show();
        return dialog;
    }
}
