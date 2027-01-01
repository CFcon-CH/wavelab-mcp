using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Tests.Clients;

public sealed class CodexClientTests : IDisposable
{
    private readonly ClientFixture fixture = new();
    private readonly CodexClient codex;

    public CodexClientTests() => codex = new CodexClient(fixture.Place);

    public static TheoryData<string> KeptNames => [.. CodexRecordings.Kept.Keys];

    public static TheoryData<string> RemovedNames => [.. CodexRecordings.Removed.Keys];

    public void Dispose() => fixture.Dispose();

    [Theory]
    [MemberData(nameof(RemovedNames))]
    public async Task AnUnchangedEntryIsRemovedAfterATrialOnACopy(string name)
    {
        var recording = CodexRecordings.Removed[name];
        await AddAsync(recording);

        var result = await codex.RemoveAsync();

        Assert.Equal(ClientOutcome.Removed, result.Outcome);
        Assert.Equal(recording.After, await File.ReadAllTextAsync(fixture.CodexSettings));
        Assert.Equal(recording.Before, await File.ReadAllTextAsync(result.Backup!));
        string[] remove = ["mcp", "remove", "wavelab"];
        Assert.Collection(fixture.Calls,
            trial => Assert.Equal((trial.Folder, true), (trial.CodexHome, trial.Arguments.SequenceEqual(remove))),
            real => Assert.Equal((null, true), (real.CodexHome, real.Arguments.SequenceEqual(remove))));
        AssertNoCopyLeft();
        Assert.Equal(ClientOutcome.NoProof, (await codex.RemoveAsync()).Outcome);
    }

    [Theory]
    [MemberData(nameof(KeptNames))]
    public async Task AnEntryStaysIfCodexWouldRemoveAnythingElse(string name)
    {
        var recording = CodexRecordings.Kept[name];
        await AddAsync(recording);

        var result = await codex.RemoveAsync();

        Assert.Equal(ClientOutcome.Changed, result.Outcome);
        fixture.AssertUntouched(fixture.CodexSettings, recording.Before);
        Assert.NotNull(Assert.Single(fixture.Calls).CodexHome);
        AssertNoCopyLeft();
        Assert.NotNull(fixture.Place.ReadProof("codex"));
    }

    [Fact]
    public async Task AddingUsesTheCommandOfCodexAndKeepsACopyOfTheSettings()
    {
        var recording = CodexRecordings.Removed["other entry unchanged"];
        await File.WriteAllTextAsync(fixture.CodexSettings, recording.First);
        fixture.Answer = CodexRecordings.Play(recording, fixture);

        var result = await codex.AddAsync();

        Assert.Equal(ClientOutcome.Added, result.Outcome);
        Assert.Equal(recording.First, await File.ReadAllTextAsync(result.Backup!));
        Assert.Equal(["list", "add", "list"], fixture.Calls.Select(call => call.Arguments[1]));
        Assert.Equal(["mcp", "add", "wavelab", "--", ClientFixture.Adapter], fixture.Calls[1].Arguments);
        Assert.Equal((fixture.Home, null), (fixture.Calls[1].Folder, fixture.Calls[1].CodexHome));
        Assert.Equal($"codex mcp add wavelab -- \"{ClientFixture.Adapter}\"", codex.AddCommand);
    }

    /// <summary>Codex would replace an entry of the same name without asking.</summary>
    [Theory]
    [InlineData("taken", nameof(ClientOutcome.Taken))]
    [InlineData("exit code", nameof(ClientOutcome.Unreadable))]
    [InlineData("no json", nameof(ClientOutcome.Unreadable))]
    [InlineData("no end", nameof(ClientOutcome.Unreadable))]
    public async Task NothingIsAddedUnlessTheNameIsProvenFree(string list, string expected)
    {
        const string Settings = "model = \"m\"\n";
        await File.WriteAllTextAsync(fixture.CodexSettings, Settings);
        fixture.Answer = _ => list switch
        {
            "taken" => CodexRecordings.List(withWaveLab: true),
            "exit code" => new CommandResult(1, "[]"),
            "no json" => new CommandResult(0, "warning"),
            _ => null,
        };

        Assert.Equal(new ClientResult(Enum.Parse<ClientOutcome>(expected), fixture.CodexSettings), await codex.AddAsync());

        Assert.Equal("list", Assert.Single(fixture.Calls).Arguments[1]);
        fixture.AssertUntouched(fixture.CodexSettings, Settings);
    }

    [Theory]
    [InlineData("", nameof(ClientOutcome.Refused))]
    [InlineData("[mcp_servers.wavelab]\ncommand = 'cut'\n", nameof(ClientOutcome.Unclear))]
    public async Task TheResultOfAddingComesFromTheSettings(string written, string expected)
    {
        fixture.Answer = call =>
        {
            if (call.Arguments[1] == "add")
                File.WriteAllText(fixture.CodexSettings, written);
            return CodexRecordings.List(withWaveLab: false);
        };

        Assert.Equal(expected, (await codex.AddAsync()).Outcome.ToString());

        fixture.Calls.Clear();
        Assert.Equal(ClientOutcome.NoProof, (await codex.RemoveAsync()).Outcome);
        Assert.Empty(fixture.Calls);
        Assert.Equal(written, await File.ReadAllTextAsync(fixture.CodexSettings));
    }

    [Fact]
    public async Task SettingsThatLostSomethingWhileAddingAreUnclear()
    {
        await File.WriteAllTextAsync(fixture.CodexSettings, "model = \"m\"\n");
        fixture.Answer = call =>
        {
            if (call.Arguments[1] == "add")
                File.WriteAllText(fixture.CodexSettings, CodexRecordings.Own);
            return CodexRecordings.List(withWaveLab: false);
        };

        var result = await codex.AddAsync();

        Assert.Equal(ClientOutcome.Unclear, result.Outcome);
        Assert.Equal("model = \"m\"\n", await File.ReadAllTextAsync(result.Backup!));
    }

    [Fact]
    public async Task AnEntryThatIsAlreadyGoneOnlyEndsTheProof()
    {
        await AddAsync(CodexRecordings.Removed["unchanged"]);
        File.Delete(fixture.CodexSettings);
        fixture.Answer = _ => new CommandResult(0, "");

        Assert.Equal(ClientOutcome.Gone, (await codex.RemoveAsync()).Outcome);

        Assert.Empty(fixture.Backups);
        Assert.Null(fixture.Place.ReadProof("codex"));
    }

    [Theory]
    [InlineData("changed during the trial", nameof(ClientOutcome.Changed))]
    [InlineData("without effect", nameof(ClientOutcome.Refused))]
    [InlineData("removes only a part", nameof(ClientOutcome.Unclear))]
    [InlineData("copy cannot be deleted", nameof(ClientOutcome.CopyLeft))]
    public async Task ADoubtKeepsTheProof(string doubt, string expected)
    {
        await AddAsync(CodexRecordings.Removed["unchanged"]);
        fixture.Answer = call =>
        {
            bool trial = call.CodexHome is not null;
            if (trial)
                File.WriteAllText(Path.Combine(call.CodexHome!, "config.toml"), "");
            if (trial && doubt == "changed during the trial")
                File.AppendAllText(fixture.CodexSettings, "# mine\n");
            if (!trial && doubt == "removes only a part")
                File.WriteAllText(fixture.CodexSettings, "[mcp_servers.wavelab]\n");
            if (doubt == "copy cannot be deleted")
                Directory.Delete(call.CodexHome!, recursive: true);
            return new CommandResult(0, "");
        };

        Assert.Equal(expected, (await codex.RemoveAsync()).Outcome.ToString());

        Assert.NotNull(fixture.Place.ReadProof("codex"));
    }

    /// <summary>Adds the entry and applies the edit of the recording. Only later calls are kept.</summary>
    private async Task AddAsync(CodexRecording recording)
    {
        await File.WriteAllTextAsync(fixture.CodexSettings, recording.First);
        fixture.Answer = CodexRecordings.Play(recording, fixture);
        var added = await codex.AddAsync();
        Assert.Equal(ClientOutcome.Added, added.Outcome);
        File.Delete(added.Backup!);
        await File.WriteAllTextAsync(fixture.CodexSettings, recording.Before);
        fixture.Calls.Clear();
    }

    private void AssertNoCopyLeft() => Assert.Empty(Directory.EnumerateDirectories(fixture.CodexFolder));
}
