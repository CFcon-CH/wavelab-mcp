using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Dispatch;

/// <summary>Owns one binding at a time. Admission, proof and quit decisions use the same gate.</summary>
internal sealed partial class WaveLabLifetime
{
    private readonly TimeProvider clock;
    private readonly Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure)> factory;
    private WaveLabBinding? binding;
    private Task<WaveLabBinding>? creation;
    private bool starting;
    private bool retiring;
    private bool ready;
    private bool lost;
    private bool cleanupFailed;
    private bool closedOnce;
    private bool restartRequired;
    private bool stopping;
    private bool releaseUnconfirmed;
    private long? quitOffer;
    private ReadinessFinding? settled;
    private DateTimeOffset lostAt;
    private WaveLabProcessState observedProcess;

    private WaveLabAbsence? absence;

    /// <summary>Set by the bridge before the first start. See <see cref="WaveLabAbsence"/>.</summary>
    public Func<int?> CountWaveLab { get; set; } = null!;
    public Lock Gate { get; } = new();
    public long Epoch { get; private set; }
    public bool IsUsable => ready;

    public WaveLabLifetime(TimeProvider clock,
        Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure)> factory)
    {
        this.clock = clock;
        this.factory = factory;
    }

    // Queue-facing decisions are called under Gate.
    public void Begin()
    {
        Epoch++;
        starting = true;
        quitOffer = null;
        settled = null;
        absence = new WaveLabAbsence(CountWaveLab, clock);
    }

    public void Settle(SessionState state)
    {
        starting = false;
        ready = state == SessionState.Ready;
        settled = new(state, clock.GetUtcNow(), ready ? binding!.Version : null);
    }

    public void Fence()
    {
        stopping = true;
        if (ready)
            RevokeReady();
    }

    public bool Usable()
    {
        Refresh();
        return IsUsable;
    }

    public bool ConfirmCandidate()
    {
        Refresh();
        return !lost && !stopping && binding is { HasProof: true };
    }

    public bool CanReportStarting => !lost && !stopping;

    public WaveLabOpening Opening(bool closed, bool blocked)
    {
        if (releaseUnconfirmed || cleanupFailed)
            return WaveLabOpening.ReleaseUnconfirmed;
        if (closed)
            return WaveLabOpening.Blocked;
        if (starting)
            return WaveLabOpening.Starting;
        if (IsUsable)
            return observedProcess switch
            {
                WaveLabProcessState.Hidden => WaveLabOpening.ConnectedHidden,
                WaveLabProcessState.WindowUnknown => WaveLabOpening.Unknown,
                _ => WaveLabOpening.Connected,
            };
        if (binding is not null)
            return binding.Exited ? WaveLabOpening.RestartRequired : WaveLabOpening.Unknown;
        if (restartRequired || blocked)
            return closedOnce ? WaveLabOpening.RestartRequired : WaveLabOpening.Blocked;
        return closedOnce ? WaveLabOpening.Closed : WaveLabOpening.CanOpen;
    }

    public WaveLabQuit Quit(bool force)
    {
        var state = Refresh();
        // An exited process cannot need protection, even if retirement is still pending.
        if (state == WaveLabProcessState.Exited)
            return WaveLabQuit.Allowed;
        if (starting)
            return WaveLabQuit.KeepRunning;
        if (creation is null && binding is not { ActivationCommitted: true })
            return WaveLabQuit.Allowed;
        if (state == WaveLabProcessState.Visible)
        {
            quitOffer = null;
            return WaveLabQuit.KeepRunning;
        }
        if (force && quitOffer == Epoch)
            return WaveLabQuit.Allowed;
        if (!force)
            quitOffer = Epoch;
        return WaveLabQuit.OfferEmergencyExit;
    }

    public WaveLabProcessState Refresh()
    {
        // Without a proof only the process lists can show the end, and never while the start or its activation is still running.
        if (!starting && binding is { HasProof: false, ActivationReturned: true, Exited: false } unproven && absence!.Look())
            unproven.MarkExited();
        var state = binding?.Read() ?? WaveLabProcessState.Unknown;
        observedProcess = state;
        if (!lost && binding is { HasProof: true } current &&
            (state is WaveLabProcessState.Unknown or WaveLabProcessState.Exited || current.Host.Completion.IsCompleted))
        {
            lost = true;
            RevokeReady();
        }
        return state;
    }

    private void RevokeReady()
    {
        ready = false;
        lostAt = clock.GetUtcNow();
    }

    public ReadinessFinding Read(ReadinessFinding finding)
    {
        lock (Gate)
        {
            Refresh();
            if (settled is { State: SessionState.Ready } && !IsUsable)
                return new(SessionState.Disconnected, lostAt, null);
            if (settled is { } current && finding.RefusalReason is null)
                return current;
            if (starting && finding.State != SessionState.ReconciliationRequired)
                return new(SessionState.Connecting, finding.ObservedAt, null);
            return finding;
        }
    }
}
