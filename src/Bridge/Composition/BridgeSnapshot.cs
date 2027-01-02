using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Everything the window shows, read at one moment.</summary>
/// <param name="Listening">False if the start was refused or the listener has ended.</param>
/// <param name="StartError">Why the bridge did not start, or null.</param>
/// <param name="BlockReason">Null without a session block, or if the block has no code of its own.</param>
/// <param name="Open">Unsettled orders. The running order is not one of them.</param>
public sealed record BridgeSnapshot(DateTimeOffset At, bool Listening, ErrorCode? StartError, SessionStatus Status, ErrorCode? BlockReason,
    int Connections, string TargetVersion, int Port, QueueView Queue, IReadOnlyList<JournalEntry> Open, LastFailure? LastFailure,
    bool OffersReading)
{
    public WaveLabOpening WaveLabOpening { get; init; }

    /// <summary>The published finding of the last order, or null. It matters only with <see cref="Open"/> and is no outcome.</summary>
    public ErrorCode? OpenFinding { get; init; }
}

/// <summary>The last refused or failed order of a connected client.</summary>
public sealed record LastFailure(ErrorCode Code, DateTimeOffset At);
