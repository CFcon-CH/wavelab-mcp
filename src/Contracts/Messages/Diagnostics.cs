using System.Text.Json.Serialization;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;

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

/// <summary>The last observed WaveLab readiness, not the current state or build of the bridge.</summary>
/// <param name="WaveLabVersion">Null: the WaveLab version has not been verified.</param>
public sealed record ReadinessFinding(SessionState State, DateTimeOffset ObservedAt, Version? WaveLabVersion)
{
    /// <summary>Reason for a refusal before activation, not a block. Cleared by the next admitted attempt.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ErrorCode? RefusalReason { get; init; }

    /// <summary>Last finding of this start attempt; after success it is history, not a current error.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StartProofFinding? StartProof { get; init; }
}

public enum StartProofStep { Census, Sample, ProcessHandle, Ipid, Callback, SecondSample, Version, Attach, Activation, Readiness }
public enum StartProofStatus { Unavailable, Conflict, Exited }

public sealed record StartProofFailure(StartProofStep Step, StartProofStatus Status, int? HResult = null);
public sealed record StartProofFinding(StartProofFailure Failure, int Attempt, long ElapsedMs);

/// <summary>Carries a bounded observation through the existing verifier port, never through COM or the journal.</summary>
public sealed class StartProofException(StartProofFailure failure) : Exception("WaveLab process proof failed.")
{
    public StartProofFailure Failure { get; } = failure;
}

/// <param name="SessionBlock">Null: the session is not blocked.</param>
public sealed record DiagnosticsReport(Guid CorrelationId, BlockFinding? SessionBlock, IReadOnlyList<CapabilityFinding> Capabilities)
    : BridgeMessage
{
    /// <summary>Absent when no readiness observation is available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReadinessFinding? Readiness { get; init; }
}
