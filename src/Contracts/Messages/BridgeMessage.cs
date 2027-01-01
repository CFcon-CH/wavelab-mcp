using System.Text.Json;
using System.Text.Json.Serialization;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Contracts.Messages;

/// <summary>Closed set of messages between adapter and bridge. Anything else ends the connection.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Refused), "refused")]
[JsonDerivedType(typeof(StatusRequest), "status_request")]
[JsonDerivedType(typeof(StatusReport), "status_report")]
[JsonDerivedType(typeof(DiagnosticsRequest), "diagnostics_request")]
[JsonDerivedType(typeof(DiagnosticsReport), "diagnostics_report")]
[JsonDerivedType(typeof(OrderRequest), "order_request")]
[JsonDerivedType(typeof(OrderCompleted), "order_completed")]
[JsonDerivedType(typeof(OrderFailed), "order_failed")]
[JsonDerivedType(typeof(MeasurementRequest), "measurement_request")]
[JsonDerivedType(typeof(MeasurementCompleted), "measurement_completed")]
[JsonDerivedType(typeof(MeasurementFailed), "measurement_failed")]
public abstract record BridgeMessage
{
    public int ProtocolVersion { get; init; } = BridgeProtocol.Version;
}

/// <summary>Opens the version check in both directions. The credentials are added with the transport.</summary>
public sealed record Hello : BridgeMessage;

/// <summary>The bridge does not accept the connection.</summary>
public sealed record Refused(ErrorCode Code) : BridgeMessage;

public sealed record StatusRequest(Guid CorrelationId) : BridgeMessage;

public sealed record StatusReport(Guid CorrelationId, SessionStatus Status) : BridgeMessage;

/// <summary>
/// Names a registered capability. Its arguments are data that the capability validates, never a script,
/// a command or a platform call.
/// </summary>
public sealed record OrderRequest(Guid CorrelationId, Guid OperationId, string Capability, JsonElement Arguments) : BridgeMessage;

/// <summary>The one clear answer to an order.</summary>
public abstract record OrderAnswer(Guid CorrelationId) : BridgeMessage;

public sealed record OrderCompleted(Guid CorrelationId, JsonElement Data) : OrderAnswer(CorrelationId);

public sealed record OrderFailed(Guid CorrelationId, ErrorCode Code) : OrderAnswer(CorrelationId);
