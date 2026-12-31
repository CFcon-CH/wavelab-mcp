using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Release;

/// <summary>For the bridge app only. Without <paramref name="activations"/> the answer is always: not proven.</summary>
public sealed class CompletionCheck(SessionJournal journal, IHostPlatform platform, IActivationEvidence? activations) : ICompletionCheck
{
    /// <summary>
    /// Needs a valid journal with exactly this order open, exactly one recorded WaveLab process, the end of all activations
    /// and no process under either recorded number. A reused number is no proof, whatever its start time.
    /// </summary>
    public async Task<bool> ProveExecutionEndedAsync(JournalEntry entry)
    {
        if (activations is null || journal.FindUnproven(entry.RequestId) is not ([var waveLab], var bridge))
            return false;
        // First the activations: afterwards no new process of this order can appear.
        return await activations.AllEndedAsync(entry)
            && platform.ProvesProcessAbsent(waveLab.Id)
            && platform.ProvesProcessAbsent(bridge.Id);
    }
}
