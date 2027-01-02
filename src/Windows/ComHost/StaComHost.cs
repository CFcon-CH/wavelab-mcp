using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.ComHost;

/// <summary>One Windows STA and one activation attempt. An unknown outcome retires this host.</summary>
[SupportedOSPlatform("windows")]
public sealed class StaComHost : IWaveLabHost
{
    private static readonly PlatformReply NotSent = new(PlatformErrors.CallRejected, false,
        new(CallStage.Invocation, CallPosition.First, CallNotExecuted: true, NoEarlierEffect: true));
    // E_FAIL is a synthetic failure when the STA cannot give a definitive reply.
    private static readonly PlatformReply Unknown = new(unchecked((int)0x80004005), false, default);
    private readonly object sync = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread worker;
    private readonly Func<IComSession> open;
    private readonly TimeProvider clock;
    private readonly TimeSpan deadline;
    private Work? active;
    private bool attempted;
    private bool opened;
    private bool stopping;
    private bool disposeRequested;

    // Only the owning STA reads or writes this reference.
    private IComSession? session;

    public StaComHost(Func<IComSession> open, TimeProvider clock, TimeSpan deadline)
    {
        this.open = open;
        this.clock = clock;
        this.deadline = deadline;
        worker = new Thread(Run) { IsBackground = true, Name = "COM STA" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    internal StaComHost(Func<IComSession> open, TimeProvider clock, TimeSpan deadline, Func<Guid, nint> factory)
        : this(open, clock, deadline) { }

    internal void BindCarrierRead(Order order, CarrierReadInput input) { }

    /// <summary>Completes after STA termination. A blocked call is not interrupted by disposal.</summary>
    public Task Completion => completion.Task;

    public Task<PlatformReply> ActivateAsync() => Submit(CallStage.Activation);

    public Task<PlatformReply> CheckReadyAsync() => Submit(CallStage.Invocation);

    // No order invocation is implemented in this slice.
    public Task<PlatformReply> ExecuteAsync(Order order) => Task.FromResult(NotSent);

    public void Dispose()
    {
        lock (sync)
        {
            if (disposeRequested)
                return;
            disposeRequested = true;
            CloseAdmission();
            Monitor.PulseAll(sync);
            wake.Set();
        }
    }

    private Task<PlatformReply> Submit(CallStage stage)
    {
        lock (sync)
        {
            if (stopping)
                return Task.FromResult(Unknown);
            if (active is not null)
                return Task.FromResult(NotSent);
            if (stage == CallStage.Activation)
            {
                if (attempted)
                    return Task.FromResult(NotSent);
                attempted = true;
            }
            else if (!opened)
            {
                return Task.FromResult(new PlatformReply(PlatformErrors.Success, false, default));
            }

            var work = new Work(stage, clock.GetTimestamp());
            work.Timer = clock.CreateTimer(Expire, work, deadline, Timeout.InfiniteTimeSpan);
            active = work;
            wake.Set();
            return work.Reply.Task;
        }
    }

    private void Expire(object? state)
    {
        lock (sync)
        {
            if (!ReferenceEquals(active, state))
                return;
            CloseAdmission();
            wake.Set();
        }
    }

    private void CloseAdmission()
    {
        stopping = true;
        if (active is { } work)
            Finish(work, Unknown);
    }

    private void Finish(Work work, PlatformReply reply)
    {
        active = null;
        work.Timer.Dispose();
        work.Reply.SetResult(reply);
    }

    private void Run()
    {
        Exception? failure = null;
        try
        {
            try
            {
                StaMessageLoop.Run(wake, RunOne);
            }
            finally
            {
                WaitForDisposal();
                try
                {
                    session?.Dispose();
                }
                finally
                {
                    wake.Dispose();
                }
            }
        }
        catch (Exception error)
        {
            failure = error;
        }
        // Queue the join only when the STA is returning; no pool worker sits idle during its lifetime.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            worker.Join();
            if (failure is null)
                completion.SetResult();
            else
                completion.SetException(failure);
        });
    }

    private void WaitForDisposal()
    {
        lock (sync)
        {
            // An unexpected end of the message pump must not release the session either.
            CloseAdmission();
            while (!disposeRequested)
                Monitor.Wait(sync);
        }
    }

    private bool RunOne()
    {
        Work work;
        lock (sync)
        {
            if (disposeRequested)
                return false;
            if (stopping)
                return true; // Keep pumping the STA while its owner retains the session.
            work = active!;
            if (Expired(work))
            {
                CloseAdmission();
                return true;
            }
            // Dispatch is committed here, but never hold this lock across COM.
        }

        PlatformReply reply = Invoke(work.Stage);
        lock (sync)
        {
            if (stopping)
                return true; // Expiry or disposal already completed the caller's reply.
            if (Expired(work))
            {
                CloseAdmission();
                return true;
            }
            opened = session is not null;
            stopping = reply.Error is not null;
            Finish(work, reply);
            return true;
        }
    }

    private bool Expired(Work work) => clock.GetElapsedTime(work.Started) >= deadline;

    private PlatformReply Invoke(CallStage stage)
    {
        try
        {
            if (stage == CallStage.Activation)
            {
                session = open();
                return new(PlatformErrors.Success, true, default);
            }
            return new(PlatformErrors.Success, session!.CheckReady(), default);
        }
        catch (Exception error)
        {
            if (error is COMException or UnauthorizedAccessException)
                return new(error.HResult, false, new(stage, CallPosition.Unknown, CallNotExecuted: false, NoEarlierEffect: false));
            return Unknown;
        }
    }

    private sealed class Work(CallStage stage, long started)
    {
        public CallStage Stage { get; } = stage;
        public long Started { get; } = started;
        public TaskCompletionSource<PlatformReply> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ITimer Timer { get; set; } = null!;
    }
}
