using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;

namespace WaveLab.Mcp.Session.Release;

/// <summary>
/// The two separate steps after an unknown outcome, started by the user in the bridge app. No MCP tool leads here.
/// Every decision relies on the journal, never on values a caller passes in.
/// </summary>
public sealed class SessionRelease(SessionJournal journal, CompletionCheck completion, IReconciliation reconciliation)
{
    /// <summary>Allows at most the comparison. The session stays blocked for normal work.</summary>
    public async Task<ReleaseOutcome> ProveExecutionEndedAsync()
    {
        if (journal.ReadOpen() is not [{ Evidence.ExecutionEnded: false } entry])
            return ReleaseOutcome.NotAllowed;
        return await completion.FindObstacleAsync(entry) ?? Describe(journal.RecordProof(entry.RequestId));
    }

    /// <summary>
    /// Frees the session only if the effect is proven separately or the order can have none. The order stays unknown and is
    /// never repeated.
    /// </summary>
    public async Task<ReleaseOutcome> ReconcileAsync(bool requestedInBridgeApp)
    {
        if (journal.BeginComparison(requestedInBridgeApp) is not { } entry)
            return ReleaseOutcome.NotAllowed;
        try
        {
            // Such an order changes nothing in a document, so there is nothing to compare. Its end is already recorded.
            if (entry.Effect == EffectClass.None)
                return Describe(journal.RecordEffect(entry.RequestId));
            if (!reconciliation.IsAvailable)
                return ReleaseOutcome.NotAvailable;
            return await reconciliation.ProveEffectAsync(entry)
                ? Describe(journal.RecordEffect(entry.RequestId))
                : ReleaseOutcome.NotProven;
        }
        finally
        {
            journal.EndComparison();
        }
    }

    private static ReleaseOutcome Describe(PublicationOutcome? stored) => stored switch
    {
        null => ReleaseOutcome.NotAllowed,
        PublicationOutcome.Published => ReleaseOutcome.Stored,
        _ => ReleaseOutcome.ProvenNotStored,
    };
}
