using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Tests.Clients;

/// <param name="First">Settings before the entry was added.</param>
/// <param name="Added">Settings after <c>codex mcp add</c>.</param>
/// <param name="Before">The same after an edit by the user.</param>
/// <param name="After">Settings after <c>codex mcp remove</c>. Null: the command failed.</param>
internal sealed record CodexRecording(string First, string Added, string Before, string? After);

/// <summary>
/// Recorded with Codex 0.180.0 on Linux, without login and network. Nothing here is derived, because the point of the trial on a
/// copy is what Codex really removes.
/// </summary>
internal static class CodexRecordings
{
    public const string Own = $"[mcp_servers.wavelab]\ncommand = '{ClientFixture.Adapter}'\n";
    private const string Command = $"command = '{ClientFixture.Adapter}'\n";
    private const string Other = "[mcp_servers.other]\ncommand = \"other\"\nargs = [\"x\"]\n";
    private const string OtherAndOwn = $"{Other}\n{Own}";
    private const string Inline = "mcp_servers.other = { command = \"other\" }\n";

    /// <summary>Codex would remove more than the entry, or it cannot remove it at all.</summary>
    public static Dictionary<string, CodexRecording> Kept { get; } = new()
    {
        ["comment above with an empty line"] = new(Other, OtherAndOwn, $"{Other}\n# mine\n\n{Own}", Other),
        ["comment directly above"] = new(Other, OtherAndOwn, $"{Other}\n# mine\n{Own}", Other),
        ["comment in the head line"] = new(Other, OtherAndOwn, $"{Other}\n[mcp_servers.wavelab] # mine\n{Command}", Other),
        ["comment in the entry"] = new(Other, OtherAndOwn, $"{Other}\n[mcp_servers.wavelab]\n# mine\n{Command}", Other),
        ["additional key"] = new(Other, OtherAndOwn, $"{OtherAndOwn}default_tools_approval_mode = \"approve\"\n", Other),
        ["sub table"] = new(Other, OtherAndOwn, $"{OtherAndOwn}\n[mcp_servers.wavelab.env]\nA = \"1\"\n", Other),
        ["sub table in quotes"] = new(Other, OtherAndOwn, $"{OtherAndOwn}\n[mcp_servers.\"wavelab\".env]\nA = \"1\"\n", Other),
        ["sub table with an escape"] = new(Other, OtherAndOwn, $"{OtherAndOwn}\n[mcp_servers.\"wave\\u006cab\".env]\nA = \"1\"\n", Other),
        ["sub table behind another entry"] = new("", Own, $"{Own}\n{Other}\n[mcp_servers.wavelab.env]\nA = \"1\"\n", $"\n{Other}"),
        ["head line in quotes"] = new(Other, OtherAndOwn, $"{Other}\n[mcp_servers.\"wavelab\"]\n{Command}", Other),
        ["broken file"] = new(Other, OtherAndOwn, $"{OtherAndOwn}broken = [\n", null),
    };

    public static Dictionary<string, CodexRecording> Removed { get; } = new()
    {
        ["unchanged"] = new("", Own, Own, ""),
        ["other entry added later"] = new("", Own, $"{Own}\n{Other}", $"\n{Other}"),
        ["comment at the end before adding"] = new("model = \"m\"\n# mine\n", $"model = \"m\"\n\n{Own}# mine\n", $"model = \"m\"\n\n{Own}# mine\n", "model = \"m\"\n# mine\n"),
        ["comment at the end after adding"] = new(Other, OtherAndOwn, $"{OtherAndOwn}# mine\n", $"{Other}# mine\n"),
        ["line ends of Windows"] = new(Other, OtherAndOwn, OtherAndOwn.Replace("\n", "\r\n", StringComparison.Ordinal), Other),
        ["parent table alone"] = new("[mcp_servers]\n", $"[mcp_servers]\n\n{Own}", $"[mcp_servers]\n\n{Own}", "[mcp_servers]\n"),
        ["parent table with another entry"] = new($"[mcp_servers]\n\n{Other}", $"[mcp_servers]\n\n{OtherAndOwn}", $"[mcp_servers]\n\n{OtherAndOwn}", $"[mcp_servers]\n\n{Other}"),
        ["other entry in one line"] = new(Inline, $"{Inline}\n{Own}", $"{Inline}\n{Own}", Inline),
        ["other entry unchanged"] = new(Other, OtherAndOwn, OtherAndOwn, Other),
    };

    /// <summary>Plays one recording. Every other state of the settings is an error of the test.</summary>
    public static Func<CommandCall, CommandResult?> Play(CodexRecording recording, ClientFixture fixture) => call =>
    {
        string file = Path.Combine(call.CodexHome ?? fixture.CodexFolder, "config.toml");
        string text = File.Exists(file) ? File.ReadAllText(file) : "";
        switch (call.Arguments[1])
        {
            case "list":
                return List(text.Contains("[mcp_servers.wavelab]", StringComparison.Ordinal));
            case "add":
                Assert.Equal(recording.First, text);
                File.WriteAllText(file, recording.Added);
                return new CommandResult(0, "");
            default:
                Assert.Equal(recording.Before, text);
                if (recording.After is null)
                    return new CommandResult(1, "");
                File.WriteAllText(file, recording.After);
                return new CommandResult(0, "");
        }
    };

    public static CommandResult List(bool withWaveLab) => new(0, withWaveLab
        ? $$"""[{ "name": "wavelab", "enabled": true, "transport": { "type": "stdio", "command": "{{ClientFixture.Adapter.Replace(@"\", @"\\", StringComparison.Ordinal)}}", "args": [] } }]"""
        : """[{ "name": "web", "enabled": true, "transport": { "type": "streamable_http", "url": "https://example.com" } }]""");
}
