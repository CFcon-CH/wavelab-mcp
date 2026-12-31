namespace WaveLab.Mcp.Session.Setup;

/// <summary>The dialog of the bridge app, not implemented before B2. No MCP tool may answer it.</summary>
public interface IReadConfirmation
{
    Task<bool> AskAsync();
}
