using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.App.Tests;

/// <summary>Answers what a test sets. It never listens, writes or starts anything.</summary>
internal sealed class FakeBridgeHost : IBridgeHost
{
    public static readonly DateTimeOffset Now = new(2026, 12, 31, 14, 7, 30, TimeSpan.Zero);

    public BridgeSnapshot Snapshot { get; set; } = Create();

    public BlockCheck Check { get; set; } = BlockCheck.ComparisonNotAvailable;

    public Task CheckRequest { get; set; } = Task.CompletedTask;

    public int Checks { get; private set; }

    public int Stops { get; private set; }

    public int OpenRequests { get; private set; }
    public Task OpenRequest { get; set; } = Task.CompletedTask;
    public List<bool> QuitRequests { get; } = [];
    public WaveLabQuit QuitDecision { get; set; } = WaveLabQuit.Allowed;
    public WaveLabQuit ForcedQuitDecision { get; set; } = WaveLabQuit.Allowed;

    public bool? Confirmed { get; private set; }

    public static BridgeSnapshot Create(SessionState state = SessionState.Disconnected, BlockScope block = BlockScope.None,
        ErrorCode? reason = null, QueueView? queue = null) =>
        new(Now, true, null, new SessionStatus(state, TimeSpan.Zero, 1, 0, block, new BridgeBuildInfo("0.1.0", "test")), reason, 0, "13", 7730,
            queue ?? new QueueView(4, null, [], []), [], null, false);

    /// <summary>A window with every optional part.</summary>
    public static BridgeSnapshot CreateUnresolved() =>
        Create(SessionState.ReconciliationRequired, BlockScope.Session, ErrorCode.PredecessorUnresolved) with
        {
            Connections = 1,
            Open = [new JournalEntry(Guid.NewGuid(), Guid.NewGuid(), 1, EffectClass.HelperDocument, Now, default, ErrorCode.OutcomeUnknown)],
        };

    public BridgeSnapshot Read() => Snapshot;

    public Task OpenWaveLabAsync()
    {
        OpenRequests++;
        return OpenRequest;
    }

    public WaveLabQuit RequestQuit(bool force)
    {
        QuitRequests.Add(force);
        return force ? ForcedQuitDecision : QuitDecision;
    }

    public async Task<BlockCheck> CheckBlockAsync()
    {
        Checks++;
        await CheckRequest;
        return Check;
    }

    public async Task<ReadSetup> AllowReadingAsync(IReadConfirmation confirmation)
    {
        Confirmed = await confirmation.AskAsync();
        return new ReadSetup(Confirmed.Value ? SetupOutcome.Completed : SetupOutcome.Declined, SurroundingsFinding.Clear);
    }

    public Task StopAsync()
    {
        Stops++;
        return Task.CompletedTask;
    }
}
