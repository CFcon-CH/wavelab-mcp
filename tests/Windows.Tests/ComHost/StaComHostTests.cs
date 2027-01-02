using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComHost;

public sealed class StaComHostTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetentionObservation = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task OpensCallsAndReleasesOnOneDedicatedSta()
    {
        var session = new Session();
        int opener = 0;
        int activations = 0;
        int caller = Environment.CurrentManagedThreadId;
        using var host = new StaComHost(() =>
        {
            Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
            opener = Environment.CurrentManagedThreadId;
            activations++;
            return session;
        }, new ManualTimeProvider(), Limit);
        Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "fixture", EffectClass.None, default);
        Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(order).WaitAsync(Watchdog)).Error);
        Assert.Null((await host.ActivateAsync().WaitAsync(Watchdog)).Error);
        Assert.Equal(ErrorCode.NotDispatched, (await host.ActivateAsync().WaitAsync(Watchdog)).Error);
        Assert.Equal(1, activations);
        Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);

        Assert.NotEqual(caller, opener);
        Assert.Equal(opener, session.CallThread);
        Assert.Equal(opener, session.ReleaseThread);
    }

    [Theory]
    [InlineData(PlatformErrors.AccessDenied, ErrorCode.AccessDenied)]
    [InlineData(PlatformErrors.CallRejected, ErrorCode.OutcomeUnknown)]
    [InlineData(PlatformErrors.RetryLater, ErrorCode.OutcomeUnknown)]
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
    public async Task RejectsAnOverlappingReadinessCheckWithoutDispatchingIt()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        int calls = 0;
        using var host = new StaComHost(() => new Session(() =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            Assert.True(release.Wait(Watchdog));
        }), new ManualTimeProvider(), Limit);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);

        Task<PlatformReply> first = host.CheckReadyAsync();
        try
        {
            await entered.Task.WaitAsync(Watchdog);
            var overlapping = host.CheckReadyAsync();
            Assert.True(overlapping.IsCompletedSuccessfully);
            Assert.Equal(ErrorCode.NotDispatched, (await overlapping).Error);
            Assert.False(first.IsCompleted);
            Assert.Equal(1, Volatile.Read(ref calls));
            release.Set();
            var reply = await first.WaitAsync(Watchdog);
            Assert.Null(reply.Error);
            Assert.True(reply.Value);
        }
        finally
        {
            host.Dispose();
            release.Set();
            await host.Completion.WaitAsync(Watchdog);
        }

        Assert.Equal(1, calls);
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
        }

        await AssertRetainedAsync(host, session);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        Assert.Equal(0, session.CallThread);
        Assert.NotEqual(0, session.ReleaseThread);
        Assert.Equal(1, opens);
    }

    [Fact]
    public async Task QueuedTimerFromACompletedCallDoesNotCloseTheHost()
    {
        var clock = new ManualTimeProvider();
        using var host = new StaComHost(() => new Session(), clock, Limit);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        clock.DeliverQueuedCallback();
        Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
    }

    [Fact]
    public async Task ExpiredAdmissionDoesNotOpenEvenIfTheTimerHasNotRun()
    {
        int opens = 0;
        var clock = new ManualTimeProvider { TickPerRead = Limit };
        using var host = new StaComHost(() =>
        {
            opens++;
            return new Session();
        }, clock, Limit);

        Assert.Equal(ErrorCode.OutcomeUnknown, (await host.ActivateAsync().WaitAsync(Watchdog)).Error);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.Equal(0, opens);
    }

    [Fact]
    public async Task ResultAtDeadlineCannotWinAgainstAQueuedTimer()
    {
        var clock = new ManualTimeProvider();
        var session = new Session();
        using var host = new StaComHost(() =>
        {
            clock.Advance(Limit, fire: false);
            return session;
        }, clock, Limit);

        Assert.Equal(ErrorCode.OutcomeUnknown, (await host.ActivateAsync().WaitAsync(Watchdog)).Error);
        await AssertRetainedAsync(host, session);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.NotEqual(0, session.ReleaseThread);
        Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
    }

    [Fact]
    public async Task UnexpectedManagedFailureIsUnknownAndStopsTheHost()
    {
        using var host = new StaComHost(() => throw new InvalidOperationException("Fixture failure"), new ManualTimeProvider(), Limit);
        Assert.Equal(ErrorCode.OutcomeUnknown, (await host.ActivateAsync().WaitAsync(Watchdog)).Error);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
    }

    [Fact]
    public async Task PermanentReadinessFailureRejectsFurtherCallsButOnlyDisposeReleases()
    {
        var session = new Session(() => throw new COMException("Fixture failure", PlatformErrors.ServerFault));
        using var host = new StaComHost(() => session, new ManualTimeProvider(), Limit);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        var failure = await host.CheckReadyAsync().WaitAsync(Watchdog);
        Assert.Equal(PlatformErrors.ServerFault, failure.Result);
        Assert.Equal(ErrorCode.OutcomeUnknown, failure.Error);
        Assert.NotEqual(failure.Result, (await host.CheckReadyAsync().WaitAsync(Watchdog)).Result);
        await AssertRetainedAsync(host, session);
        host.Dispose();
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.Equal(session.CallThread, session.ReleaseThread);
        Assert.Equal(1, session.Releases);
    }

    [Fact]
    public async Task LateReadinessCannotPublishAndIsRetainedUntilDispose()
    {
        var clock = new ManualTimeProvider();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var session = new Session(() =>
        {
            entered.SetResult();
            Assert.True(release.Wait(Watchdog));
        });
        using var host = new StaComHost(() => session, clock, Limit);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        var pending = host.CheckReadyAsync();
        try
        {
            await entered.Task.WaitAsync(Watchdog);
            clock.Advance(Limit);
            Assert.Equal(ErrorCode.OutcomeUnknown, (await pending.WaitAsync(Watchdog)).Error);
            Assert.False(host.Completion.IsCompleted);
        }
        finally
        {
            release.Set();
        }
        await AssertRetainedAsync(host, session);
        Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.False((await pending).Value);
        Assert.Equal(session.CallThread, session.ReleaseThread);
        Assert.Equal(1, session.Releases);
    }

    private static async Task AssertRetainedAsync(StaComHost host, Session session)
    {
        var observation = Task.Delay(RetentionObservation);
        Assert.Same(observation, await Task.WhenAny(host.Completion, observation));
        Assert.Equal(0, session.Releases);
    }

    [Fact]
    public async Task MessageLoopQuitDoesNotOwnTheSession()
    {
        var session = new Session(() => QueueNative.PostQuit(0));
        using var host = new StaComHost(() => session, new ManualTimeProvider(), Limit);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        await AssertRetainedAsync(host, session);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.Equal(1, session.Releases);
    }

    [Fact]
    public async Task CleanupFailureIsObservedWithoutMakingTheHostAvailable()
    {
        var failure = new InvalidOperationException("Fixture cleanup failure");
        using var host = new StaComHost(() => new FailingRelease(failure), new ManualTimeProvider(), Limit);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        host.Dispose();
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => host.Completion.WaitAsync(Watchdog)));
        Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
    }

    [Fact]
    public async Task MessageLoopHandlesAnEmptyQueueMessagesQuitAndAnInvalidWaitHandle()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var unsignalled = new AutoResetEvent(false);
                var handle = unsignalled.SafeWaitHandle;
                Assert.True(StaMessageLoop.DispatchOne());
                // Use a non-null invalid handle before posting anything to this private queue.
                using var invalid = new SafeWaitHandle(0x7FFFFFFC, ownsHandle: false);
                Assert.Throws<Win32Exception>(() => StaMessageLoop.WaitAndDispatch(invalid, UnexpectedWork));
                Assert.NotEqual(0, QueueNative.PostThread(QueueNative.ThreadId(), 0, 0, 0)); // WM_NULL
                Assert.True(StaMessageLoop.WaitAndDispatch(handle, UnexpectedWork));
                QueueNative.PostQuit(0);
                Assert.False(StaMessageLoop.WaitAndDispatch(handle, UnexpectedWork));
                result.SetResult();
            }
            catch (Exception error)
            {
                result.SetException(error);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(Watchdog);
    }

    private static bool UnexpectedWork() => throw new InvalidOperationException("No work was signalled.");

    private static class QueueNative
    {
        internal static readonly ThreadIdCall ThreadId = Bind<ThreadIdCall>("kernel32.dll", "GetCurrentThreadId");
        internal static readonly PostThreadCall PostThread = Bind<PostThreadCall>("user32.dll", "PostThreadMessageW");
        internal static readonly PostQuitCall PostQuit = Bind<PostQuitCall>("user32.dll", "PostQuitMessage");

        private static T Bind<T>(string library, string export) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(
            NativeLibrary.GetExport(NativeLibrary.Load(library, typeof(QueueNative).Assembly, DllImportSearchPath.System32), export));

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate uint ThreadIdCall();
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate int PostThreadCall(uint thread, uint message, nuint wParam, nint lParam);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void PostQuitCall(int code);
    }

    private sealed class FailingRelease(InvalidOperationException failure) : IComSession
    {
        public bool CheckReady() => true;
        public void Dispose() => throw failure;
    }

    private sealed class Session(Action? onCheckReady = null) : IComSession
    {
        public int CallThread { get; private set; }
        public int ReleaseThread { get; private set; }
        private int releases;
        public int Releases => Volatile.Read(ref releases);

        public bool CheckReady()
        {
            CallThread = Environment.CurrentManagedThreadId;
            onCheckReady?.Invoke();
            return true;
        }

        public void Dispose()
        {
            ReleaseThread = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref releases);
        }
    }
}
