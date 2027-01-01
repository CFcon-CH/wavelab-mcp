using System.Text.Json.Nodes;
using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Tests.Clients;

public sealed class ClaudeClientTests : IDisposable
{
    private const string Others = """{"theme":"dark","mcpServers":{"other":""" + ClientFixture.OtherServer + "}}";
    private readonly ClientFixture fixture = new();
    private readonly ClaudeClient claude;

    public ClaudeClientTests() => claude = new ClaudeClient(fixture.Place);

    public void Dispose() => fixture.Dispose();

    [Fact]
    public async Task AddingAndRemovingLeavesEverythingElseAsItWas()
    {
        await File.WriteAllTextAsync(fixture.ClaudeSettings, Others);

        var added = await claude.AddAsync();

        Assert.Equal(ClientOutcome.Added, added.Outcome);
        Assert.Equal(Others, await File.ReadAllTextAsync(added.Backup!));
        Assert.Equal(["mcp", "add", "--scope", "user", "wavelab", "--", ClientFixture.Adapter], fixture.Calls[0].Arguments);
        Assert.Equal($"claude mcp add --scope user wavelab -- \"{ClientFixture.Adapter}\"", claude.AddCommand);

        var removed = await claude.RemoveAsync();

        Assert.Equal(ClientOutcome.Removed, removed.Outcome);
        Assert.Equal(["mcp", "remove", "--scope", "user", "wavelab"], fixture.Calls[1].Arguments);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Others), JsonNode.Parse(await File.ReadAllTextAsync(fixture.ClaudeSettings))));
        Assert.Equal(2, fixture.Backups.Length);
        Assert.Equal(ClientOutcome.NoProof, (await claude.RemoveAsync()).Outcome);
    }

    [Fact]
    public async Task WithoutSettingsThereIsNothingToSave()
    {
        var added = await claude.AddAsync();

        Assert.Equal(new ClientResult(ClientOutcome.Added, fixture.ClaudeSettings), added);
        Assert.Empty(fixture.Backups);
    }

    [Theory]
    [InlineData("""{"mcpServers":{"wavelab":{}}}""", nameof(ClientOutcome.Taken))]
    [InlineData("""{"mcpServers":""", nameof(ClientOutcome.Unreadable))]
    public async Task ATakenOrUnreadableSourceStopsBeforeTheCommand(string settings, string expected)
    {
        await File.WriteAllTextAsync(fixture.ClaudeSettings, settings);

        Assert.Equal(new ClientResult(Enum.Parse<ClientOutcome>(expected), fixture.ClaudeSettings), await claude.AddAsync());

        Assert.Empty(fixture.Calls);
        fixture.AssertUntouched(fixture.ClaudeSettings, settings);
    }

    [Theory]
    [InlineData("""{"theme":"dark"}""", nameof(ClientOutcome.Refused))]
    [InlineData("""{"mcpServers":{}}""", nameof(ClientOutcome.Refused))]
    [InlineData("""{"mcpServers":{"wavelab":{"command":"cut"}}}""", nameof(ClientOutcome.Unclear))]
    [InlineData("""{"mcpServers":{"wavelab":{}}}""", nameof(ClientOutcome.Unclear))]
    [InlineData("""{"mcpServers":""", nameof(ClientOutcome.Unclear))]
    public async Task TheResultOfAddingComesFromTheSettings(string written, string expected)
    {
        fixture.Answer = _ =>
        {
            File.WriteAllText(fixture.ClaudeSettings, written);
            return null;
        };

        Assert.Equal(expected, (await claude.AddAsync()).Outcome.ToString());

        fixture.Calls.Clear();
        Assert.Equal(ClientOutcome.NoProof, (await claude.RemoveAsync()).Outcome);
        Assert.Empty(fixture.Calls);
        Assert.Equal(written, await File.ReadAllTextAsync(fixture.ClaudeSettings));
    }

    [Theory]
    [InlineData("""{"mcpServers":{"wavelab":{"type":"stdio","command":"other","args":[],"env":{}}}}""")]
    [InlineData("""{"mcpServers":""")]
    public async Task AChangedOrUnreadableEntryStays(string settings)
    {
        await claude.AddAsync();
        await File.WriteAllTextAsync(fixture.ClaudeSettings, settings);
        fixture.Calls.Clear();

        Assert.Equal(ClientOutcome.Changed, (await claude.RemoveAsync()).Outcome);

        Assert.Empty(fixture.Calls);
        fixture.AssertUntouched(fixture.ClaudeSettings, settings);
        Assert.NotNull(fixture.Place.ReadProof("claude"));
    }

    [Fact]
    public async Task AnEntryThatIsAlreadyGoneOnlyEndsTheProof()
    {
        await claude.AddAsync();
        File.Delete(fixture.ClaudeSettings);

        Assert.Equal(ClientOutcome.Gone, (await claude.RemoveAsync()).Outcome);

        Assert.Null(fixture.Place.ReadProof("claude"));
    }

    [Fact]
    public async Task ACommandWithoutEffectKeepsTheProof()
    {
        await claude.AddAsync();
        fixture.Answer = _ => new CommandResult(1, "");

        Assert.Equal(ClientOutcome.Refused, (await claude.RemoveAsync()).Outcome);

        Assert.NotNull(fixture.Place.ReadProof("claude"));
    }

    /// <summary>Both cases are found before anything else, for adding and for removing.</summary>
    [Fact]
    public async Task AMissingCommandOrMovedSettingsChangeNothing()
    {
        await claude.AddAsync();
        string settings = await File.ReadAllTextAsync(fixture.ClaudeSettings);
        fixture.Calls.Clear();

        fixture.Missing.Add("claude");
        var missing = new ClientResult(ClientOutcome.CommandMissing, "claude");
        Assert.Equal((missing, missing), (await claude.AddAsync(), await claude.RemoveAsync()));
        fixture.Variables["CLAUDE_CONFIG_DIR"] = "elsewhere";
        var moved = new ClientResult(ClientOutcome.Redirected, "CLAUDE_CONFIG_DIR");
        Assert.Equal((moved, moved), (await claude.AddAsync(), await claude.RemoveAsync()));

        Assert.Empty(fixture.Calls);
        fixture.AssertUntouched(fixture.ClaudeSettings, settings);
    }
}
