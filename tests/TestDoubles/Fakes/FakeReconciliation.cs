using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.TestDoubles.Fakes;

/// <summary>Stands in for the comparison with WaveLab. Its calls are never evidence of a real comparison.</summary>
public sealed class FakeReconciliation : IReconciliation
{
    public bool IsAvailable { get; set; }
    public bool EffectProven { get; set; }
    public int Calls { get; private set; }

    public Task<bool> ProveEffectAsync(JournalEntry entry)
    {
        Calls++;
        return Task.FromResult(EffectProven);
    }
}
