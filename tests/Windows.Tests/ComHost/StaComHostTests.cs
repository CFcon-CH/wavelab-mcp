using System.Runtime.InteropServices;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComHost;

public sealed class StaComHostTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task OpensCallsAndReleasesOnOneDedicatedSta()
    {
        var session = new Session();
        int opener = 0;
        int caller = Environment.CurrentManagedThreadId;
        using var host = new StaComHost(() =>
        {
            Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
            opener = Environment.CurrentManagedThreadId;
            return session;
        }, new ManualTimeProvider(), Limit);
        IPlatformAccess access = host;

        Assert.False((await access.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        Assert.Null((await access.ActivateAsync().WaitAsync(Watchdog)).Error);
        Assert.True((await access.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);

        Assert.NotEqual(caller, opener);
        Assert.Equal(opener, session.CallThread);
        Assert.Equal(opener, session.ReleaseThread);
    }

    [Theory]
    [InlineData(PlatformErrors.AccessDenied, ErrorCode.AccessDenied)]
    [InlineData(PlatformErrors.Disconnected, ErrorCode.OutcomeUnknown)]
    [InlineData(unchecked((int)0x80004005), ErrorCode.OutcomeUnknown)]
    public async Task ReportsOriginalActivationFailureWithoutAnotherAttempt(int hr, ErrorCode expected)
    {
        int opens = 0;
        using var host = new StaComHost(() =>
        {
            Interlocked.Increment(ref opens);
            throw new COMException("Fixture failure", hr);
        }, new ManualTimeProvider(), Limit);

        PlatformReply reply = await host.ActivateAsync().WaitAsync(Watchdog);
        Assert.Equal(hr, reply.Result);
        Assert.Equal(expected, reply.Error);
        Assert.False(reply.Value);
        Assert.False((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.Equal(1, opens);
    }

    [Fact]
    public async Task BlockedActivationExpiresWithoutStartingAnotherAndLateReturnIsOnlyReleased()
    {
        var clock = new ManualTimeProvider();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var session = new Session();
        int opens = 0;
        using var host = new StaComHost(() =>
        {
            Interlocked.Increment(ref opens);
            entered.SetResult();
            Assert.True(release.Wait(Watchdog));
            return session;
        }, clock, Limit);

        Task<PlatformReply> activation = host.ActivateAsync();
        try
        {
            await entered.Task.WaitAsync(Watchdog);
            Assert.False((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
            Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
            clock.Advance(Limit - TimeSpan.FromTicks(1));
            Assert.False(activation.IsCompleted);
            clock.Advance(TimeSpan.FromTicks(1));
            Assert.Equal(ErrorCode.OutcomeUnknown, (await activation.WaitAsync(Watchdog)).Error);
            Assert.False(host.Completion.IsCompleted);
            Assert.Equal(0, session.ReleaseThread);
            Assert.False((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
            Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
            Assert.Equal(1, Volatile.Read(ref opens));
        }
        finally
        {
            release.Set();
            await host.Completion.WaitAsync(Watchdog);
        }

        Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        Assert.Equal(0, session.CallThread);
        Assert.NotEqual(0, session.ReleaseThread);
        Assert.Equal(1, opens);
    }

    private sealed class Session : IComSession
    {
        public int CallThread { get; private set; }
        public int ReleaseThread { get; private set; }

        public bool CheckReady()
        {
            CallThread = Environment.CurrentManagedThreadId;
            return true;
        }

        public void Dispose() => ReleaseThread = Environment.CurrentManagedThreadId;
    }
}
