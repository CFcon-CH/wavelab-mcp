namespace WaveLab.Mcp.Contracts.Errors;

public enum FailureKind
{
    // Platform answers. "NotExecuted" needs the first call of the order and both proofs of PlatformCallEvidence.
    BusyNotExecuted,
    BusyUnproven,
    RejectedNotExecuted,
    RejectedUnproven,
    Unavailable,
    PlatformDisconnected,
    ServerFault,
    UnknownPlatformError,

    // Deadlines
    QueueWaitExpired,
    ExecutionExpired,
    VerificationExpired,
    StartExpiredSettled,
    StartExpiredUnsettled,

    /// <summary>The order ended, but the journal could not record it durably.</summary>
    CompletionNotRecorded,

    // The client is gone. A dispatched order runs to its end, its result is shown in the bridge app only.
    StdinEndBeforeDispatch,
    StdinEndAfterDispatch,
    ClientLostBeforeDispatch,
    ClientLostAfterDispatch,

    /// <summary>Used for reconciliation only. It does not change the answer already given.</summary>
    LateResult,
}

/// <summary>Effect, block and answer come from the catalog, so an event cannot contradict its code.</summary>
public sealed record FailureEvent(FailureKind Kind, ErrorPhase Phase, ErrorCode Code)
{
    public ErrorEntry Error => ErrorCatalog.Get(Code);
}

/// <summary>Exactly one phase and one code per <see cref="FailureKind"/>.</summary>
public static class FailureEvents
{
    private static readonly Dictionary<FailureKind, FailureEvent> Rows = new FailureEvent[]
    {
        new(FailureKind.BusyNotExecuted, ErrorPhase.Execution, ErrorCode.NotDispatched),
        new(FailureKind.BusyUnproven, ErrorPhase.Execution, ErrorCode.OutcomeUnknown),
        new(FailureKind.RejectedNotExecuted, ErrorPhase.Execution, ErrorCode.NotDispatched),
        new(FailureKind.RejectedUnproven, ErrorPhase.Execution, ErrorCode.OutcomeUnknown),
        new(FailureKind.Unavailable, ErrorPhase.Execution, ErrorCode.OutcomeUnknown),
        new(FailureKind.PlatformDisconnected, ErrorPhase.Execution, ErrorCode.OutcomeUnknown),
        new(FailureKind.ServerFault, ErrorPhase.Execution, ErrorCode.OutcomeUnknown),
        new(FailureKind.UnknownPlatformError, ErrorPhase.Execution, ErrorCode.OutcomeUnknown),
        new(FailureKind.QueueWaitExpired, ErrorPhase.Queue, ErrorCode.ExpiredBeforeDispatch),
        new(FailureKind.ExecutionExpired, ErrorPhase.Execution, ErrorCode.OutcomeUnknown),
        new(FailureKind.VerificationExpired, ErrorPhase.Verification, ErrorCode.OutcomeUnknown),
        new(FailureKind.StartExpiredSettled, ErrorPhase.Activation, ErrorCode.StartFailed),
        new(FailureKind.StartExpiredUnsettled, ErrorPhase.Activation, ErrorCode.OutcomeUnknown),
        new(FailureKind.CompletionNotRecorded, ErrorPhase.Verification, ErrorCode.OutcomeUnknown),
        new(FailureKind.StdinEndBeforeDispatch, ErrorPhase.Queue, ErrorCode.NotDispatched),
        new(FailureKind.StdinEndAfterDispatch, ErrorPhase.Retrieval, ErrorCode.ResultNotAvailable),
        new(FailureKind.ClientLostBeforeDispatch, ErrorPhase.Queue, ErrorCode.NotDispatched),
        new(FailureKind.ClientLostAfterDispatch, ErrorPhase.Retrieval, ErrorCode.ResultNotAvailable),
        new(FailureKind.LateResult, ErrorPhase.Verification, ErrorCode.OutcomeUnknown),
    }.ToDictionary(row => row.Kind);

    public static IReadOnlyCollection<FailureEvent> All => Rows.Values;

    public static FailureEvent Get(FailureKind kind) => Rows[kind];
}
