using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Clients;

/// <summary>Everything the dialog and the uninstaller may do with the clients of this user.</summary>
internal sealed class ClientSetup(ClientPlace place)
{
    public Client Claude { get; } = new ClaudeClient(place);

    public Client Codex { get; } = new CodexClient(place);

    /// <summary>
    /// A local code session loads the servers of Claude Desktop and of Claude Code. So the user has to look into Claude Desktop
    /// every time, whatever this program knows about earlier steps.
    /// </summary>
    public async Task<ClientResult> AddClaudeAsync(DesktopAnswer desktop) => desktop switch
    {
        DesktopAnswer.Absent => await Claude.AddAsync().ConfigureAwait(false),
        DesktopAnswer.Present => new ClientResult(ClientOutcome.DesktopTaken),
        DesktopAnswer.Unsure => new ClientResult(ClientOutcome.DesktopUnsure),
        _ => new ClientResult(ClientOutcome.DesktopNotAnswered),
    };

    public Task<ConnectionFinding> CheckAsync() => ConnectionCheck.RunAsync(place.Adapter, ConnectionCheck.Limit);

    /// <summary>For the uninstaller. Returns what it has to tell the user.</summary>
    public async Task<string> RemoveAllAsync()
    {
        string claude = ClientTexts.Describe(Claude, await Claude.RemoveAsync().ConfigureAwait(false));
        string codex = ClientTexts.Describe(Codex, await Codex.RemoveAsync().ConfigureAwait(false));
        return string.Join(Environment.NewLine + Environment.NewLine, claude, codex, ClientTexts.StaysAfterUninstall);
    }
}
