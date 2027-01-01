using System.Text.Json.Serialization;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Messages;

/// <summary>Closed list of the capabilities a diagnosis may name. No other name is sent or accepted.</summary>
public enum CapabilityName
{
    Connect,
    CheckReady,
    CarrierSelftest,
    MontageOverview,
    ListClips,
    InspectClip,
    PlanClipMove,
    ApplyClipMove,
    VerifyChange,
    RenderCopy,
    MeasureLoudness,
}

/// <summary>An existing block. Text and scope of its code are in <see cref="ErrorCatalog"/>, order data is never part of it.</summary>
/// <param name="Reason">Null: not yet available.</param>
public sealed record BlockFinding(ErrorCode? Reason);

/// <param name="Block">Null: not blocked. A capability that does not exist yet is blocked without a reason.</param>
/// <param name="Released">The bridge accepts orders for it. A missing block alone does not say so.</param>
[method: JsonConstructor]
public readonly record struct CapabilityFinding(CapabilityName Name, BlockFinding? Block, bool Released);

/// <summary>Answered by the bridge itself, never through the queue.</summary>
public sealed record DiagnosticsRequest(Guid CorrelationId) : BridgeMessage;

/// <param name="SessionBlock">Null: the session is not blocked.</param>
public sealed record DiagnosticsReport(Guid CorrelationId, BlockFinding? SessionBlock, IReadOnlyList<CapabilityFinding> Capabilities)
    : BridgeMessage;
