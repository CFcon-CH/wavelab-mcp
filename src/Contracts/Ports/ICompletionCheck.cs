namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>Started by the user in the bridge app only. No MCP tool leads here.</summary>
public interface ICompletionCheck
{
    /// <summary>
    /// True only if independent evidence shows that neither a call nor a pending activation of this order can still act.
    /// It says nothing about the effect.
    /// </summary>
    Task<bool> ProveExecutionEndedAsync(JournalEntry entry);
}
