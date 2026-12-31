namespace WaveLab.Mcp.Contracts.States;

/// <summary>Preconditions of any work in the session. The default value proves nothing.</summary>
public readonly record struct SessionProof(bool JournalValid, bool OwnershipValid);

/// <summary>Two separate statements about one order. The default value proves nothing.</summary>
/// <param name="ExecutionEnded">Neither an earlier call nor a pending activation can still act.</param>
/// <param name="EffectProven">What the order changed is known.</param>
public readonly record struct OrderEvidence(bool ExecutionEnded, bool EffectProven)
{
    /// <summary>Normal dispatch of the next order.</summary>
    public bool AllowsDispatch(SessionProof session) => AllowsWork(session) && EffectProven;

    /// <summary>Comparison with WaveLab to settle the effect. Only the user can request it, in the bridge app.</summary>
    public bool AllowsReconciliation(SessionProof session, bool requestedInBridgeApp) =>
        AllowsWork(session) && !EffectProven && requestedInBridgeApp;

    private bool AllowsWork(SessionProof session) => ExecutionEnded && session.JournalValid && session.OwnershipValid;
}
