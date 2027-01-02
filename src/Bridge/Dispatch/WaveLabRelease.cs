using System.Diagnostics.CodeAnalysis;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Dispatch;

internal sealed partial class WaveLabLifetime
{
    private static readonly TimeSpan ReleaseLimit = DeadlineTable.Get(DeadlineKind.Verification).Limit;

    /// <summary>Only a retained exit proof or an established absence permits retiring an activated binding.</summary>
    public void RetireExited(bool unsettled)
    {
        if (retiring || cleanupFailed || binding is not { Exited: true } old)
            return;
        restartRequired = unsettled;
        retiring = true;
        _ = ReleaseForReplacementAsync(old);
    }

    public Task<bool> DiscardUnusedAsync(WaveLabBinding unused) => ReleaseForReplacementAsync(unused);

    private async Task<bool> ReleaseForReplacementAsync(WaveLabBinding old)
    {
        using var limit = new CancellationTokenSource(ReleaseLimit, clock);
        Task release;
        lock (Gate)
            release = old.Release();
        bool ended = await ConfirmReleaseAsync(release, limit.Token).ConfigureAwait(false);
        lock (Gate)
        {
            retiring = false;
            cleanupFailed |= !ended;
            if (!ended || stopping)
                return false;
            closedOnce |= old.Exited;
            old.DropProof();
            binding = null;
            lost = false;
            return true;
        }
    }

    public bool TryCreate([NotNullWhen(true)] out Task<WaveLabBinding>? opening)
    {
        lock (Gate)
        {
            // The order queue reserves a single start only after retirement completes.
            if (stopping)
            {
                opening = null;
                return false;
            }
            // Track even a slow factory so Stop can request release if the host appears after the deadline.
            creation = Task.Run(() =>
            {
                try
                {
                    var created = factory();
                    lock (Gate)
                        return binding = new WaveLabBinding(created.Host, created.Verify, created.ReadFailure);
                }
                finally
                {
                    lock (Gate)
                        creation = null;
                }
            });
            opening = creation;
            return true;
        }
    }

    public bool MayActivate(WaveLabBinding candidate)
    {
        lock (Gate)
        {
            if (!CanCall(candidate))
                return false;
            candidate.ActivationCommitted = true;
            return true;
        }
    }

    public bool MayCheckReady(WaveLabBinding candidate)
    {
        lock (Gate)
            return CanCall(candidate);
    }

    private bool CanCall(WaveLabBinding candidate) => !stopping && !candidate.Host.Completion.IsCompleted;

    public bool Attach(WaveLabBinding candidate, VerifiedWaveLab proof)
    {
        lock (Gate)
        {
            if (stopping)
            {
                WaveLabBinding.Drop(proof);
                return false;
            }
            candidate.Attach(proof);
            return ConfirmCandidate();
        }
    }

    public async Task StopAsync()
    {
        using var limit = new CancellationTokenSource(ReleaseLimit, clock);
        Task<WaveLabBinding>? pending;
        lock (Gate)
        {
            Fence();
            pending = creation;
        }
        // This observes a late factory too, without making Stop wait indefinitely for its result.
        bool ended = await ConfirmReleaseAsync(ReleaseCurrentAsync(pending), limit.Token).ConfigureAwait(false);
        lock (Gate)
            releaseUnconfirmed = !ended;
    }

    private async Task ReleaseCurrentAsync(Task<WaveLabBinding>? pending)
    {
        if (pending is not null)
            await IgnoreFailureAsync(pending).ConfigureAwait(false);
        Task? release;
        lock (Gate)
        {
            binding?.DropProof();
            release = binding?.Release();
        }
        if (release is not null)
            await release.ConfigureAwait(false);
    }

    private static async Task<bool> ConfirmReleaseAsync(Task release, CancellationToken token)
    {
        try
        {
            await release.WaitAsync(token).ConfigureAwait(false);
            return !token.IsCancellationRequested;
        }
        catch (Exception)
        {
            // A timeout or a fault is not proof of release. Observe later task faults as well.
            _ = IgnoreFailureAsync(release);
            return false;
        }
    }

    private static async Task IgnoreFailureAsync(Task task) => await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
}
