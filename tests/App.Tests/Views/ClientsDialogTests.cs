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
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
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
        Assert.DoesNotContain(dialog.GetLogicalDescendants().OfType<RadioButton>(), option => option.IsChecked == true);
        Assert.DoesNotContain(HeadlessApp.TextsOf(dialog), text => text == ClientTexts.DesktopTitle);
        ChooseWay(dialog, ClientTexts.ChooseCode);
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

    /// <summary>The entry is already written, but the command has not ended. If the app broke off here, nothing would claim the entry.</summary>
    [Fact]
    public Task TheDialogStaysUntilItsStepHasEnded() => HeadlessApp.RunAsync(() =>
    {
        using var written = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        fixture.Answer = call =>
        {
            var result = fixture.PlayClaude(call);
            written.Set();
            return end.Wait(Limit) ? result : null;
        };
        var window = new MainWindow(new FakeBridgeHost(), AppIcon.ForThisComputer(permitted: false), () => { }, new ClientSetup(fixture.Place));
        window.Show(WindowContent.From(FakeBridgeHost.Create(), TimeZoneInfo.Utc));
        window.Show();
        HeadlessApp.Click(window, ClientTexts.Title);
        var dialog = Assert.Single(window.OwnedWindows);
        Choose(dialog, 0, 3);
        HeadlessApp.Click(dialog, "Bei Claude Code eintragen");
        Assert.True(written.Wait(Limit));

        HeadlessApp.Click(dialog, ClientTexts.Close);
        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Same(dialog, Assert.Single(window.OwnedWindows));
        Assert.Equal((true, true), (window.IsVisible, dialog.IsVisible));
        Assert.False(HeadlessApp.ButtonOf(dialog, "Bei Claude Code eintragen").IsEffectivelyEnabled);
        Assert.Contains(ClientTexts.Working, HeadlessApp.TextsOf(dialog));
        Assert.Null(fixture.Place.ReadProof("claude"));
        end.Set();
        Assert.StartsWith("Claude Code: WaveLab ist eingetragen.", ResultOf(dialog), StringComparison.Ordinal);
        Assert.NotNull(fixture.Place.ReadProof("claude"));
        HeadlessApp.Click(dialog, ClientTexts.Close);
        Assert.Empty(window.OwnedWindows);
        Assert.Single(fixture.Calls);
    });

    [Fact]
    public Task OnlyTheStepsOfTheChosenWayAreShown() => HeadlessApp.RunAsync(() =>
    {
        var dialog = Open();
        string[] ways = [ClientTexts.DesktopPrepare, "Bei Claude Code eintragen"];
        Assert.DoesNotContain(ways, way => HeadlessApp.ButtonOf(dialog, way).IsEffectivelyVisible);

        ChooseWay(dialog, ClientTexts.ChooseDesktop);
        Assert.Equal([true, false], ways.Select(way => HeadlessApp.ButtonOf(dialog, way).IsEffectivelyVisible));

        ChooseWay(dialog, ClientTexts.ChooseCode);
        Assert.Equal([false, true], ways.Select(way => HeadlessApp.ButtonOf(dialog, way).IsEffectivelyVisible));
    });

    internal static void ChooseWay(Window dialog, string way) =>
        dialog.GetLogicalDescendants().OfType<RadioButton>().Single(option => Equals(option.Content, way)).IsChecked = true;

    private static RadioButton[] OptionsOf(Window dialog) =>
        [.. dialog.GetLogicalDescendants().OfType<DesktopQuestions>().Single().GetLogicalDescendants().OfType<RadioButton>()];

    /// <summary>Three options per list: absent, present, unsure.</summary>
    internal static void Choose(Window dialog, params int[] chosen)
    {
        foreach (int index in chosen)
            OptionsOf(dialog)[index].IsChecked = true;
    }

    /// <summary>Clicks, waits for the end of the step and returns its result. A short step may have ended before the click returns.</summary>
    internal static string After(Window dialog, string button)
    {
        HeadlessApp.Click(dialog, button);
        string result = ResultOf(dialog);
        Assert.True(HeadlessApp.ButtonOf(dialog, button).IsEffectivelyEnabled);
        return result;
    }

    /// <summary>Waits for the end of the step that is running.</summary>
    internal static string ResultOf(Window dialog)
    {
        var result = dialog.GetLogicalDescendants().OfType<TextBlock>().Single(text => text.Name == "result");
        var waited = Stopwatch.StartNew();
        while (result.Text == ClientTexts.Working)
        {
            Assert.True(waited.Elapsed < Limit);
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
        return result.Text!;
    }

    private ClientsDialog Open()
    {
        var dialog = new ClientsDialog(new ClientSetup(fixture.Place));
        dialog.Show();
        return dialog;
    }
}
