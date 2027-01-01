using System.Text.Json;

namespace WaveLab.Mcp.App.Clients;

/// <summary>Claude Code. Its entry for the user also applies to local code sessions of the desktop app.</summary>
internal sealed class ClaudeClient(ClientPlace place) : Client(place, "claude", "CLAUDE_CONFIG_DIR")
{
    public override string DisplayName => "Claude Code";

    public override string Settings { get; } = Path.Combine(place.Home, ".claude.json");

    protected override string[] AddArguments => ["mcp", "add", "--scope", "user", Entry, "--", Place.Adapter];

    protected override string[] RemoveArguments => ["mcp", "remove", "--scope", "user", Entry];

    protected override async Task<ClientResult> AddAsync(string command)
    {
        if (new ClaudeSources(Settings, Place.Adapter).Look() is { } found)
            return new ClientResult(found.Taken ? ClientOutcome.Taken : ClientOutcome.Unreadable, found.Source);
        await ChangeAsync(command, AddArguments).ConfigureAwait(false);
        if (ReadEntry() is not { } entry)
            return Result(ClientOutcome.Refused);
        if (!ClaudeSources.Starts(entry, Place.Adapter))
            return Result(ClientOutcome.Unclear);
        StoreProof(entry.GetRawText());
        return Result(ClientOutcome.Added);
    }

    protected override async Task<ClientResult> RemoveAsync(string command, string proof)
    {
        if (ReadEntry() is not { } entry)
            return Finish(ClientOutcome.Gone);
        if (!JsonElement.DeepEquals(entry, JsonElement.Parse(proof)))
            return Result(ClientOutcome.Changed);
        await ChangeAsync(command, RemoveArguments).ConfigureAwait(false);
        return ReadEntry() is null ? Finish(ClientOutcome.Removed) : Result(ClientOutcome.Refused);
    }

    private JsonElement? ReadEntry() => ClaudeSources.Read(Settings) is { } user && user.TryGetProperty("mcpServers", out var servers)
        && servers.TryGetProperty(Entry, out var entry) ? entry : null;
}
