using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>The start time tells a process apart from a later one with a reused number.</summary>
public sealed record ProcessIdentity(int Id, DateTimeOffset StartedAt);

/// <summary>Metadata of one order. Never scripts, audio data, document names or marker texts.</summary>
public sealed record JournalEntry(Guid RequestId, Guid OperationId, long Generation, EffectClass Effect, DateTimeOffset IntentAt,
    OrderEvidence Evidence, ErrorCode? Error)
{
    /// <summary>Null until the platform process is known. A start may still be pending then.</summary>
    public ProcessIdentity? Process { get; init; }
}
