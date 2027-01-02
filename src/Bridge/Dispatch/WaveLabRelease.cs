using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Dispatch;

internal sealed partial class WaveLabLifetime
{
    private static readonly TimeSpan ReleaseLimit = DeadlineTable.Get(DeadlineKind.Verification).Limit;

    /// <summary>Only a retained exit proof permits retiring an activated binding for a new attempt.</summary>
    public async Task<bool> RetireAsync()
    {
        WaveLabBinding old;
        lock (Gate)
        {
            if (stopping || cleanupFailed)
                return false;
            if (binding is null)
                return true;
            if (Refresh() != WaveLabProcessState.Exited)
                return false;
            old = binding;
        }
        return await ReleaseForReplacementAsync(old).ConfigureAwait(false);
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
            cleanupFailed |= !ended;
            if (!ended || stopping)
                return false;
            closedOnce |= old.Exited;
            old.DropProof();
            binding = null;
            lost = false;
            // Keep the reservation starting while the new guard checks the surroundings.
            retiring = false;
            return true;
        }
    }

    public Task<WaveLabBinding>? Create()
    {
        lock (Gate)
        {
            if (stopping || !starting || binding is not null || creation is not null)
                return null;
            // Track even a slow factory so Stop can request release if the host appears after the deadline.
            creation = Task.Run(() =>
            {
                try
                {
                    var (host, verify) = factory();
                    lock (Gate)
                        return binding = new WaveLabBinding(host, verify);
                }
                finally
                {
                    lock (Gate)
                        creation = null;
                }
            });
            return creation;
        }
    }

    public bool MayActivate(WaveLabBinding candidate)
    {
        lock (Gate)
        {
            if (stopping || !starting || !ReferenceEquals(binding, candidate) || candidate.Host.Completion.IsCompleted)
                return false;
            candidate.ActivationCommitted = true;
            return true;
        }
    }

    public bool MayCheckReady(WaveLabBinding candidate)
    {
        lock (Gate)
            return !stopping && starting && ReferenceEquals(binding, candidate) && !candidate.Host.Completion.IsCompleted;
    }

    public bool Attach(WaveLabBinding candidate, VerifiedWaveLab proof)
    {
        lock (Gate)
        {
            if (stopping || !ReferenceEquals(candidate, binding))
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
