using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Release;

/// <summary>
/// For the bridge app only. Without <paramref name="activations"/> the answer for an order with an effect is always: not proven.
/// </summary>
/// <param name="countWaveLab">Zero: two complete process lists in a row show no WaveLab program. Null: a list is not complete.</param>
public sealed class CompletionCheck(SessionJournal journal, IHostPlatform platform, IActivationEvidence? activations,
    Func<Task<int?>> countWaveLab) : ICompletionCheck
{
    public async Task<bool> ProveExecutionEndedAsync(JournalEntry entry) => await FindObstacleAsync(entry) is null;

    /// <summary>
    /// Needs a valid journal with exactly this order open and no process under any recorded number. A reused number is no
    /// proof, whatever its start time. Null: proven.
    /// </summary>
    internal async Task<ReleaseOutcome?> FindObstacleAsync(JournalEntry entry)
    {
        if (journal.FindUnproven(entry.RequestId) is not { } order)
            return ReleaseOutcome.NotProven;
        if (entry.Effect == EffectClass.None)
            return await FindRunningAsync(order.Processes, order.Bridge);
        return await ProveWithActivationsAsync(entry, order.Processes, order.Bridge) ? null : ReleaseOutcome.NotProven;
    }

    /// <summary>An order without an effect leaves nothing in a document. Only running programs can stand against its end.</summary>
    private async Task<ReleaseOutcome?> FindRunningAsync(IReadOnlyList<ProcessIdentity> waveLabs, ProcessIdentity bridge)
    {
        // First the bridge: as long as it runs, it could start WaveLab after the lists.
        if (!platform.ProvesProcessAbsent(bridge.Id))
            return ReleaseOutcome.BridgeEndNotProven;
        if (await countWaveLab() is not { } running)
            return ReleaseOutcome.ProcessesUnreadable;
        if (running != 0)
            return ReleaseOutcome.WaveLabRunning;
        return waveLabs.All(waveLab => platform.ProvesProcessAbsent(waveLab.Id)) ? null : ReleaseOutcome.WaveLabEndNotProven;
    }

    /// <summary>Needs exactly one recorded WaveLab process and the end of all activations.</summary>
    private async Task<bool> ProveWithActivationsAsync(JournalEntry entry, IReadOnlyList<ProcessIdentity> waveLabs, ProcessIdentity bridge)
    {
        if (activations is null || waveLabs.Count != 1)
            return false;
        // First the activations: afterwards no new process of this order can appear.
        return await activations.AllEndedAsync(entry)
            && platform.ProvesProcessAbsent(waveLabs[0].Id)
            && platform.ProvesProcessAbsent(bridge.Id);
    }
}
