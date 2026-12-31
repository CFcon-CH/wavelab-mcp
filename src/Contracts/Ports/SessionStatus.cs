using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>What every admitted client may see. Of a block only its existence and scope, never the order behind it.</summary>
/// <param name="Age">Time since the state was observed. A status is never presented as a fresh finding.</param>
public sealed record SessionStatus(SessionState State, TimeSpan Age, long Generation, int QueueDepth, BlockScope Block, BridgeBuildInfo Build);
