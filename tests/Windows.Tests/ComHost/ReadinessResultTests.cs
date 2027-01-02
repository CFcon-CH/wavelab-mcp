using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComHost;

public sealed class ReadinessResultTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(PlatformErrors.CallRejected)]
    [InlineData(PlatformErrors.RetryLater)]
    public async Task BusyIsNotReadyAndTheSameHostCanObserveReady(int busy)
    {
        var session = new NativeReplySession(busy, PlatformErrors.Success);
        using var host = new StaComHost(() => session, new ManualTimeProvider(), Watchdog);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        var first = await host.CheckReadyAsync().WaitAsync(Watchdog);
        Assert.Null(first.Error);
        Assert.False(first.Value);
        Assert.Equal(1, session.Calls);
        Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        Assert.Equal(2, session.Calls);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
    }

    [Theory]
    [InlineData(PlatformErrors.CallRejected)]
    [InlineData(PlatformErrors.RetryLater)]
    public async Task PersistentBusyEndsAtTheOriginalDeadlineWithoutVerifyingOrReleasing(int busy)
    {
        var clock = new PollingClock();
        var session = new NativeReplySession(busy, busy);
        int opens = 0;
        int verifies = 0;
        using var host = new StaComHost(() =>
        {
            opens++;
            return session;
        }, new ManualTimeProvider(), Watchdog);
        var parts = HostParts.ForThisComputer() with
        {
            Clock = clock,
            ReadProcesses = () => new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess },
        };
        using var ownership = parts.Ownership;
        parts = ConnectionTools.Register(parts, null, host, () =>
        {
            verifies++;
            return new Version(1, 2);
        });
        var connect = Assert.IsType<ICapability>(parts.Capabilities.Find("connect"), exactMatch: false);
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "connect", EffectClass.None,
            JsonSerializer.SerializeToElement(new { allow_start = true }));
        var attempt = connect.ExecuteAsync(order);
        await clock.NextPollAsync();
        clock.AdvancePoll();
        await clock.NextPollAsync();
        Assert.False(attempt.IsCompleted);
        clock.ExpireStart();

        var result = Assert.IsType<OrderFailed>(await attempt.WaitAsync(Watchdog));
        Assert.Equal(ErrorCode.OutcomeUnknown, result.Code);
        Assert.Equal(SessionState.ReconciliationRequired, parts.ReadReadiness!()!.State);
        Assert.Equal(1, opens);
        Assert.Equal(0, verifies);
        Assert.Equal(2, session.Calls);
        Assert.False(host.Completion.IsCompleted);
        Assert.Equal(0, session.Releases);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.Equal(1, session.Releases);
    }

    internal sealed class PollingClock : TimeProvider
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
        private readonly Channel<bool> scheduled = Channel.CreateUnbounded<bool>();
        private readonly ManualTimeProvider deadline = new();
        private readonly ManualTimeProvider poll = new();

        public override long TimestampFrequency => deadline.TimestampFrequency;
        public override long GetTimestamp() => deadline.GetTimestamp();
        public void AdvancePoll()
        {
            deadline.Advance(Interval);
            poll.Advance(Interval);
        }

        public void ExpireStart() => deadline.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit - deadline.GetElapsedTime(0));
        public Task<bool> NextPollAsync() => scheduled.Reader.ReadAsync().AsTask().WaitAsync(Watchdog);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Interval)
                return deadline.CreateTimer(callback, state, dueTime, period);
            var timer = poll.CreateTimer(callback, state, dueTime, period);
            scheduled.Writer.TryWrite(true);
            return timer;
        }
    }

    private sealed class NativeReplySession(params int[] results) : IComSession
    {
        public int Calls { get; private set; }
        private int releases;
        public int Releases => Volatile.Read(ref releases);

        public unsafe bool CheckReady()
        {
            // Drive the actual IDispatch::Invoke call site with an ABI-shaped fixture.
            // This supplies a raw HRESULT; it does not simulate a server-side message filter.
            nint* table = stackalloc nint[7];
            table[6] = (nint)(delegate* unmanaged<nint, int, nint, uint, ushort, nint, nint, nint, nint, int>)&Invoke;
            nint* dispatch = stackalloc nint[2] { (nint)table, results[Calls++] };
            return DispatchNative.IsReady((nint)dispatch);
        }

        [UnmanagedCallersOnly]
        private static unsafe int Invoke(nint self, int member, nint iid, uint locale, ushort flags,
            nint args, nint result, nint exception, nint errorIndex)
        {
            int hr = (int)((nint*)self)[1];
            if (hr == PlatformErrors.Success)
            {
                *(ushort*)result = 11; // VT_BOOL
                *(short*)(result + 8) = -1;
            }
            return hr;
        }

        public void Dispose() => Interlocked.Increment(ref releases);
    }
}
