using WaveLab.Mcp.Bridge.Diagnostics;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Transport.Listener;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>
/// One running bridge. It starts with the constructor: ownership, journal, port. Without ownership neither the journal nor the
/// port is touched. It stops in reverse order, so the next bridge never finds the journal still in use.
/// </summary>
public sealed class BridgeHost : IBridgeHost
{
    private readonly HostParts parts;
    private readonly SessionJournal journal;
    private readonly OrderQueue queue;
    private readonly MessageDispatch dispatch;
    private readonly SessionRelease release;
    private readonly CancellationTokenSource stop = new();
    private readonly Task<ErrorCode?> serving;
    private readonly Lock shutdown = new();
    private readonly bool ownsWaveLabLifetime;
    private Task? stopping;

    public BridgeHost(HostParts parts)
    {
        this.parts = parts;
        if (parts.WaveLab is { } waveLab)
            waveLab.CountWaveLab = CountWaveLab;
        var refusal = parts.Ownership.Acquire();
        ownsWaveLabLifetime = refusal is null && parts.WaveLab is not null;
        journal = new SessionJournal(parts.Ownership, parts.Folders, parts.Platform, parts.Clock, parts.Process);
        var state = journal.FindBlock() == ErrorCode.PredecessorUnresolved ? SessionState.ReconciliationRequired : SessionState.Disconnected;
        queue = new OrderQueue(journal, parts.Capabilities, parts.Permission, parts.Clock, state, journal.Generation, parts.WaveLab);
        dispatch = new MessageDispatch(queue, new BridgeDiagnostics(queue, journal, parts.Capabilities, parts.Permits, parts.ReadReadiness),
            new MeasurementService(parts.AudioFiles, parts.Measuring, parts.Clock), parts.Clock);
        release = new SessionRelease(journal, new CompletionCheck(journal, parts.Platform, parts.Activations, ConfirmWaveLabCountAsync),
            parts.Reconciliation);
        serving = ServeAsync(refusal);
    }

    private bool Listening => !serving.IsCompleted;

    public BridgeSnapshot Read()
    {
        // The queue knows whether the open entry of the journal is a running order or an unsettled one.
        var status = queue.Read(out var opening, out var view);
        return new BridgeSnapshot(parts.Clock.GetUtcNow(), Listening, serving.IsCompletedSuccessfully ? serving.Result : null, status,
            status.Block == BlockScope.Session ? journal.FindBlock() : null, dispatch.Connections, parts.Folders.TargetVersion,
            BridgeListener.Port, view, status.State == SessionState.ReconciliationRequired ? journal.ReadOpen() : [],
            ReadLastFailure(), OffersReading()) { WaveLabOpening = opening, OpenFinding = journal.ReadFinding()?.Error };
    }

    public Task OpenWaveLabAsync() => queue.OpenWaveLabAsync();

    public WaveLabQuit RequestQuit(bool force) => queue.RequestQuit(force);

    private LastFailure? ReadLastFailure()
    {
        var direct = dispatch.LastFailure;
        if (parts.ReadReadiness?.Invoke() is not { RefusalReason: { } reason } finding)
            return direct;
        if (direct is not null && direct.At > finding.ObservedAt)
            return direct;
        return new LastFailure(reason, finding.ObservedAt);
    }

    public async Task<BlockCheck> CheckBlockAsync()
    {
        if (queue.Read().State != SessionState.ReconciliationRequired)
            return BlockCheck.NothingOpen;
        var ended = await release.ProveExecutionEndedAsync().ConfigureAwait(false);
        var compared = await release.ReconcileAsync(requestedInBridgeApp: true).ConfigureAwait(false);
        // Both steps start a new generation. The queue keeps the block as long as the journal does.
        queue.Observe(SessionState.Disconnected, journal.Generation);
        return Describe(ended, compared);
    }

    public async Task<ReadSetup> AllowReadingAsync(IReadConfirmation confirmation)
    {
        var surroundings = new SurroundingsCheck(parts.ReadProcesses);
        if (!OffersReading())
            return new ReadSetup(SetupOutcome.NotAcquired, surroundings.Finding);
        // Stays on the thread of the window, because the confirmation is a dialog.
        var outcome = await new SessionSetup(parts.Ownership, parts.Folders, parts.Platform, parts.Clock)
            .AllowReadingAsync(surroundings, confirmation).ConfigureAwait(false);
        return new ReadSetup(outcome, surroundings.Finding);
    }

    public Task StopAsync()
    {
        lock (shutdown)
            return stopping ??= StopCoreAsync();
    }

    private async Task StopCoreAsync()
    {
        await queue.CloseAsync().ConfigureAwait(false);
        Task releaseWaveLab = queue.ReleaseWaveLabAsync();
        if (Listening)
            await stop.CancelAsync().ConfigureAwait(false);
        await ((Task)serving).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await releaseWaveLab.ConfigureAwait(false);
        if (ownsWaveLabLifetime)
            ReleaseOwnership();
        stop.Dispose();
    }

    private void ReleaseOwnership()
    {
        journal.Dispose();
        parts.Ownership.Dispose();
    }

    private bool OffersReading() => parts.ReadingUnlocked && parts.OnWindows && journal.FindBlock() == ErrorCode.InstallationUnproven;

    /// <summary>Null after a stop. An exception means that the listener has failed.</summary>
    private async Task<ErrorCode?> ServeAsync(ErrorCode? refusal)
    {
        try
        {
            return refusal ?? await parts.Listen(new LentOwnership(parts.Ownership), dispatch.HandleAsync, dispatch.Reports, parts.Clock, stop.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            await queue.CloseAsync().ConfigureAwait(false);
            // A failed listener is not consent to release a live WaveLab reference.
            if (!ownsWaveLabLifetime)
                ReleaseOwnership();
        }
    }

    private static BlockCheck Describe(ReleaseOutcome ended, ReleaseOutcome compared)
    {
        if (ended == ReleaseOutcome.ProvenNotStored)
            return BlockCheck.NotStored;
        return compared switch
        {
            ReleaseOutcome.Stored => BlockCheck.Released,
            ReleaseOutcome.ProvenNotStored => BlockCheck.NotStored,
            ReleaseOutcome.NotAvailable => BlockCheck.ComparisonNotAvailable,
            ReleaseOutcome.NotProven => BlockCheck.EffectNotProven,
            _ => DescribeObstacle(ended),
        };
    }

    private static BlockCheck DescribeObstacle(ReleaseOutcome ended) => ended switch
    {
        ReleaseOutcome.NotProven => BlockCheck.EndNotProven,
        ReleaseOutcome.BridgeEndNotProven => BlockCheck.BridgeEndNotProven,
        ReleaseOutcome.WaveLabRunning => BlockCheck.WaveLabRunning,
        ReleaseOutcome.WaveLabEndNotProven => BlockCheck.WaveLabEndNotProven,
        ReleaseOutcome.ProcessesUnreadable => BlockCheck.ProcessesUnreadable,
        _ => BlockCheck.NotPossible,
    };

    private int? CountWaveLab() => new SurroundingsCheck(parts.ReadProcesses).Observe().WaveLabCount;

    private Task<int?> ConfirmWaveLabCountAsync() => new WaveLabAbsence(CountWaveLab, parts.Clock).CountAsync();

    /// <summary>The listener ends its ownership before the journal is closed. The host keeps the real one until then.</summary>
    private sealed class LentOwnership(ISessionOwnership held) : ISessionOwnership
    {
        public bool IsHeld => held.IsHeld;

        public ErrorCode? Acquire() => held.Acquire();

        public void Dispose()
        {
            // Nothing to release here.
        }
    }
}
