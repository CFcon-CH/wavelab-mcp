using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>There is no comparison with WaveLab before S9. The block stays.</summary>
public sealed class NoReconciliation : IReconciliation
{
    public bool IsAvailable => false;

    public Task<bool> ProveEffectAsync(JournalEntry entry) => Task.FromResult(false);
}
