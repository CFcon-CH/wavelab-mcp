using System.Text.Json.Nodes;
using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Tests.Clients;

/// <summary>A user folder of its own and stand-ins for both commands. No client of this computer is read or started.</summary>
internal sealed class ClientFixture : IDisposable
{
    public const string Adapter = @"C:\Users\Müller\AppData\Local\Programs\WaveLab MCP Bridge\Adapter.exe";
    public const string OtherServer = """{ "command": "other", "args": ["x"] }""";

    public ClientFixture()
    {
        Home = Directory.CreateTempSubdirectory("wavelab-p1-").FullName;
        ClaudeSettings = Path.Combine(Home, ".claude.json");
        CodexFolder = Directory.CreateDirectory(Path.Combine(Home, ".codex")).FullName;
        CodexSettings = Path.Combine(CodexFolder, "config.toml");
        Answer = PlayClaude;
        Opening = Opened.Add;
        Place = new ClientPlace(Home, Path.Combine(Home, "data"), Adapter)
        {
            Find = name => Missing.Contains(name) ? null : name,
            Variable = name => Variables.GetValueOrDefault(name),
            RunAsync = RunAsync,
            Clock = new StandingClock(),
            Open = file => Opening(file),
        };
    }

    public string Home { get; }

    public string ClaudeSettings { get; }

    public string CodexFolder { get; }

    public string CodexSettings { get; }

    public ClientPlace Place { get; }

    public HashSet<string> Missing { get; } = [];

    public Dictionary<string, string> Variables { get; } = [];

    /// <summary>Every command that was started, with its arguments.</summary>
    public List<CommandCall> Calls { get; } = [];

    public Func<CommandCall, CommandResult?> Answer { get; set; }

    /// <summary>Every file that was opened.</summary>
    public List<string> Opened { get; } = [];

    public Action<string> Opening { get; set; }

    public string[] Backups => [.. Directory.EnumerateFiles(Home, "*.bak", SearchOption.AllDirectories)];

    /// <summary>What Claude Code 2.1.358 does to its file, as far as the entry is concerned.</summary>
    public CommandResult PlayClaude(CommandCall call)
    {
        var user = File.Exists(ClaudeSettings) ? JsonNode.Parse(File.ReadAllText(ClaudeSettings))!.AsObject() : [];
        var servers = user["mcpServers"] as JsonObject ?? [];
        user["mcpServers"] = servers;
        if (call.Arguments[1] == "add")
            servers.Add(Client.Entry, new JsonObject { ["type"] = "stdio", ["command"] = call.Arguments[^1], ["args"] = new JsonArray(), ["env"] = new JsonObject() });
        else
            servers.Remove(Client.Entry);
        File.WriteAllText(ClaudeSettings, user.ToJsonString());
        return new CommandResult(0, "");
    }

    public void AssertUntouched(string file, string content)
    {
        Assert.Equal(content, File.ReadAllText(file));
        Assert.Empty(Backups);
    }

    public void Dispose() => Directory.Delete(Home, recursive: true);

    private Task<CommandResult?> RunAsync(CommandCall call)
    {
        Calls.Add(call);
        return Task.FromResult(Answer(call));
    }

    /// <summary>Several steps in the same millisecond are possible, so here it is always the same one.</summary>
    private sealed class StandingClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
    }
}
