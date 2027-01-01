using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Tests.Clients;

public sealed class ClientSetupTests : IDisposable
{
    private readonly ClientFixture fixture = new();
    private readonly ClientSetup setup;

    public ClientSetupTests() => setup = new ClientSetup(fixture.Place);

    public void Dispose() => fixture.Dispose();

    /// <summary>No proof and no file of an extension exist here. The question comes anyway.</summary>
    [Theory]
    [InlineData(nameof(DesktopAnswer.NotAnswered), nameof(ClientOutcome.DesktopNotAnswered))]
    [InlineData(nameof(DesktopAnswer.Present), nameof(ClientOutcome.DesktopTaken))]
    [InlineData(nameof(DesktopAnswer.Unsure), nameof(ClientOutcome.DesktopUnsure))]
    [InlineData(nameof(DesktopAnswer.Absent), nameof(ClientOutcome.Added))]
    public async Task ClaudeCodeIsSetUpOnlyIfClaudeDesktopHasNoWaveLab(string answer, string expected)
    {
        const string Settings = """{"theme":"dark"}""";
        await File.WriteAllTextAsync(fixture.ClaudeSettings, Settings);

        Assert.Equal(expected, (await setup.AddClaudeAsync(Enum.Parse<DesktopAnswer>(answer))).Outcome.ToString());

        if (expected == nameof(ClientOutcome.Added))
            return;
        Assert.Empty(fixture.Calls);
        fixture.AssertUntouched(fixture.ClaudeSettings, Settings);
    }

    [Fact]
    public async Task TheUninstallerRemovesTheEntryAndSaysWhatStays()
    {
        await setup.AddClaudeAsync(DesktopAnswer.Absent);
        string report = Path.Combine(fixture.Home, "report.txt");

        Assert.Equal(0, Program.RemoveClients(setup, report));

        Assert.Equal([0xEF, 0xBB, 0xBF], (await File.ReadAllBytesAsync(report))[..3]);
        string text = await File.ReadAllTextAsync(report);
        Assert.Contains("Claude Code: Der Eintrag ist entfernt.", text, StringComparison.Ordinal);
        Assert.Contains("Von Hand entfernen: codex mcp remove wavelab", text, StringComparison.Ordinal);
        Assert.DoesNotContain(fixture.Place.Data, text, StringComparison.Ordinal);
        Assert.EndsWith(ClientTexts.StaysAfterUninstall, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProofThatCannotBeReadKeepsItsEntryAndTheOtherClientIsStillRemoved()
    {
        await setup.AddClaudeAsync(DesktopAnswer.Absent);
        string settings = await File.ReadAllTextAsync(fixture.ClaudeSettings);
        fixture.Answer = CodexRecordings.Play(CodexRecordings.Removed["unchanged"], fixture);
        Assert.Equal(ClientOutcome.Added, (await setup.Codex.AddAsync()).Outcome);
        fixture.Calls.Clear();

        string text;
        await using (File.Open(Path.Combine(fixture.Place.Data, "claude.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            text = await setup.RemoveAllAsync();

        Assert.Contains($"Er bleibt stehen. Von Hand entfernen: {setup.Claude.RemoveCommand}", text, StringComparison.Ordinal);
        Assert.Contains("Codex: Der Eintrag ist entfernt.", text, StringComparison.Ordinal);
        Assert.All(fixture.Calls, call => Assert.Equal("codex", call.File));
        Assert.Equal(settings, await File.ReadAllTextAsync(fixture.ClaudeSettings));
    }

    /// <summary>Nobody has confirmed the removal, so file and proof have to outlive the program.</summary>
    [Theory]
    [InlineData(true, "Von der Bridge stammt „WaveLab MCP ")]
    [InlineData(false, "Die Bridge kann die Herkunft nicht bestätigen.")]
    public async Task TheUninstallerLeavesTheExtensionAndSaysSo(bool confirmed, string expected)
    {
        setup.Desktop.Prepare(DesktopAnswer.Absent);
        if (confirmed)
            setup.Desktop.ConfirmInstalled();

        string text = await setup.RemoveAllAsync();

        Assert.Contains($"Claude Desktop: {expected}", text, StringComparison.Ordinal);
        Assert.Contains($"bleiben in {fixture.Place.Data}", text, StringComparison.Ordinal);
        Assert.True(File.Exists(setup.Desktop.Package));
        Assert.Equal(confirmed, fixture.Place.HasProof("claude-desktop"));
    }

    [Fact]
    public async Task ACopyNeverReplacesAnEarlierOneFromTheSameMoment()
    {
        string[] contents = ["first", "second", "third"];
        var copies = new List<string>();
        foreach (string content in contents)
        {
            await File.WriteAllTextAsync(fixture.ClaudeSettings, content);
            copies.Add(fixture.Place.BackUp(fixture.ClaudeSettings)!);
        }

        Assert.Equal(contents, copies.Select(File.ReadAllText));
    }

    /// <summary>This goes through the real start of the program. It ends before any client is looked at.</summary>
    [Fact]
    public void WithoutAReportNothingIsRemoved() => Assert.Throws<DirectoryNotFoundException>(
        () => Program.Main([Program.RemoveClientsSwitch, Path.Combine(fixture.Home, "missing", "report.txt")]));

    [Fact]
    public void EveryOutcomeHasItsOwnText()
    {
        var outcomes = Enum.GetValues<ClientOutcome>();
        string[] texts = [.. outcomes.Select(outcome => ClientTexts.Describe(setup.Codex, new ClientResult(outcome, "somewhere")))];

        Assert.Equal(outcomes.Length, texts.Distinct().Count());
        Assert.EndsWith("\nSicherung: copy", ClientTexts.Describe(setup.Codex, new ClientResult(ClientOutcome.Added, null, "copy")), StringComparison.Ordinal);
    }

    [Fact]
    public void TheProgramOfThisInstallationIsUsed()
    {
        var place = ClientPlace.ForThisComputer();

        Assert.True(File.Exists(place.Adapter), place.Adapter);
        Assert.EndsWith(Path.Combine("CFcon", "WaveLabMcpClients"), place.Data, StringComparison.Ordinal);
        Assert.Null(place.Find("wavelab-p1-no-such-command"));
        var refusal = Record.Exception(() => place.Open(Path.Combine(fixture.Home, "missing.mcpb")));
        Assert.True(refusal is not null || !OperatingSystem.IsWindows());
    }
}
