using System.Collections.Immutable;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Bridge.Dispatch;

/// <summary>App-only snapshot; never contains order IDs, parameters or payloads.</summary>
public sealed record QueueView(int Capacity, RunningOrderView? Running,
    ImmutableArray<WaitingOrderView> Waiting, ImmutableArray<DetachedOrderView> Detached);

public sealed record RunningOrderView(string Capability, DateTimeOffset StartedAt);

public sealed record WaitingOrderView(string Capability, DateTimeOffset ExpiresAt);

/// <summary>Null error means the order finished successfully.</summary>
public sealed record DetachedOrderView(string Capability, ErrorCode? Error, DateTimeOffset FinishedAt);
