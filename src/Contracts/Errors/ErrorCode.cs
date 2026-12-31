namespace WaveLab.Mcp.Contracts.Errors;

/// <summary>Closed list of failures. Meaning, block and next step are in <see cref="ErrorCatalog"/>.</summary>
public enum ErrorCode
{
    /// <summary>First on purpose: a value nobody set must never read as harmless.</summary>
    OutcomeUnknown,
    NotDispatched,
    NotReady,
    QueueFull,
    ExpiredBeforeDispatch,
    SessionInUse,
    PortInUse,
    BridgeNotRunning,
    ClientNotAuthorized,
    ProtocolMismatch,
    Disconnected,
    Conflict,
    VerificationFailed,
    PayloadTooLarge,
    SnapshotStale,
    ResultNotAvailable,
    StartForbidden,
    PredecessorUnresolved,
    JournalMissing,
    JournalUnreadable,
    JournalUnwritable,
    InstallationUnproven,
    AccessDenied,
    ClassNotRegistered,
    StartFailed,
    ProfileMismatch,
    PresetMismatch,
    ResponseInvalid,
    InvalidArguments,
}
