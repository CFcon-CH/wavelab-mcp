using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Dispatch;

/// <summary>Owns one binding at a time. Admission, proof and quit decisions use the same gate.</summary>
internal sealed partial class WaveLabLifetime
{
    private readonly TimeProvider clock;
    private readonly Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify)> factory;
    private WaveLabBinding? binding;
    private Task<WaveLabBinding>? creation;
    private bool starting;
    private bool retiring;
    private bool ready;
    private bool lost;
    private bool cleanupFailed;
    private bool closedOnce;
    private bool stopping;
    private bool releaseUnconfirmed;
    private long? quitOffer;
    private ReadinessFinding? settled;
    private DateTimeOffset lostAt;

    public Lock Gate { get; } = new();
    public long Epoch { get; private set; }
    public bool IsUsable => ready && !lost && !stopping;

    public WaveLabLifetime(TimeProvider clock, Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify)> factory)
    {
        this.clock = clock;
        this.factory = factory;
    }

    // Queue-facing decisions are called under Gate.
    public void Begin()
    {
        Epoch++;
        starting = true;
        retiring = binding is not null;
        quitOffer = null;
        settled = null;
    }

    public void Settle(SessionState state)
    {
        starting = retiring = false;
        ready = state == SessionState.Ready;
        settled = new(state, clock.GetUtcNow(), ready ? binding!.Version : null);
    }

    public void Fence() => stopping = true;

    public bool Usable()
    {
        Refresh();
        return IsUsable;
    }

    public bool ConfirmCandidate()
    {
        Refresh();
        return starting && !retiring && !lost && !stopping && binding is { HasProof: true };
    }

    public bool CanReportStarting()
    {
        Refresh();
        return starting && !stopping && (retiring || !lost);
    }

    public WaveLabOpening Opening(bool closed, bool blocked)
    {
        if (releaseUnconfirmed || cleanupFailed)
            return WaveLabOpening.ReleaseUnconfirmed;
        if (closed)
            return WaveLabOpening.Unavailable;
        if (starting)
            return WaveLabOpening.Starting;
        if (lost && binding is not { Exited: true })
            return WaveLabOpening.RestartRequired;
        if (IsUsable)
            return WaveLabOpening.Connected;
        if (blocked || binding is { Exited: false })
            return WaveLabOpening.RestartRequired;
        return binding is null && !closedOnce ? WaveLabOpening.CanOpen : WaveLabOpening.Closed;
    }

    public WaveLabQuit Quit(bool force)
    {
        var state = Refresh();
        // An exited process cannot need protection. If this is retirement in a pending reopen, the queue fences the replacement now.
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
        var state = binding?.Read() ?? WaveLabProcessState.Unknown;
        if (!lost && binding is { HasProof: true } current &&
            (state is WaveLabProcessState.Unknown or WaveLabProcessState.Exited || current.Host.Completion.IsCompleted))
        {
            lost = true;
            lostAt = clock.GetUtcNow();
        }
        return state;
    }

    public ReadinessFinding Read(ReadinessFinding finding)
    {
        lock (Gate)
        {
            Refresh();
            if (settled is { State: SessionState.Ready } && !IsUsable)
                return new(SessionState.Disconnected, lost ? lostAt : clock.GetUtcNow(), null);
            if (settled is { } current && finding.RefusalReason is null)
                return current;
            if (starting && finding.State != SessionState.ReconciliationRequired)
                return new(SessionState.Connecting, finding.ObservedAt, null);
            return finding;
        }
    }
}
