using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Contracts.Errors;

/// <summary>What the adapter found while connecting.</summary>
public enum ConnectionFinding
{
    /// <summary>No transport connection, because nothing listens on the port.</summary>
    NoListener,

    /// <summary>The other side is demonstrably not the bridge.</summary>
    ForeignListener,
    CredentialRejected,
    VersionMismatch,

    // Incomplete check: proves neither a foreign listener nor a missing bridge.
    SilentUntilDeadline,
    ClosedEarly,
    InvalidReply,
}

public sealed record ConnectionFailure(ErrorCode Code, ConnectionFinding Reason);

/// <summary>The adapter's view. Execution, effect and block of an order are decided by the journal of the bridge.</summary>
public static class ConnectionErrors
{
    private static readonly Dictionary<ConnectionFinding, ErrorCode> Codes = new()
    {
        [ConnectionFinding.NoListener] = ErrorCode.BridgeNotRunning,
        [ConnectionFinding.ForeignListener] = ErrorCode.PortInUse,
        [ConnectionFinding.CredentialRejected] = ErrorCode.ClientNotAuthorized,
        [ConnectionFinding.VersionMismatch] = ErrorCode.ProtocolMismatch,
        [ConnectionFinding.SilentUntilDeadline] = ErrorCode.Disconnected,
        [ConnectionFinding.ClosedEarly] = ErrorCode.Disconnected,
        [ConnectionFinding.InvalidReply] = ErrorCode.Disconnected,
    };

    /// <summary>No order has been sent. Diagnostic calls are no orders and report this state as well.</summary>
    public static ConnectionFailure BeforeFirstOrder(ConnectionFinding finding) => new(Codes[finding], finding);

    /// <summary>The connection was lost after an order had been sent. A received answer to it stays valid.</summary>
    public static OrderAnswer AfterSend(Guid correlationId, OrderAnswer? received) =>
        received?.CorrelationId == correlationId ? received : new OrderFailed(correlationId, ErrorCode.OutcomeUnknown);
}
