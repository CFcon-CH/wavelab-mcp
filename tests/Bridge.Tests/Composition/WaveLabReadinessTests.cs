using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class WaveLabReadinessTests
{
    [Theory]
    [InlineData("ready", 2)]
    [InlineData("error", 2)]
    [InlineData("second_process", 1)]
    [InlineData("deadline", 1)]
    [InlineData("stop", 1)]
    public async Task ANotReadyReplyOnlyRetriesWhileTheSameStartIsStillAdmitted(string next, int expectedChecks)
    {
        var clock = new PollClock();
        var totalStart = DeadlineTable.Get(DeadlineKind.TotalStart).Limit;
        int checks = 0;
        bool secondProcess = false;
        var instance = new LifetimeHost
        {
            ReadReady = () =>
            {
                if (Interlocked.Increment(ref checks) == 1)
                {
                    if (next == "deadline")
                        clock.Advance(totalStart - TimeSpan.FromMilliseconds(100));
                    return new(PlatformErrors.Success, false, default);
                }
                return new(next == "error" ? PlatformErrors.AccessDenied : PlatformErrors.Success, next == "ready", default);
            },
        };
        await using var test = await LifetimeFixture.StartAsync([instance], clock: clock, readProcesses: () =>
        {
            var processes = new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess };
            if (instance.Activations != 0)
                processes[Environment.ProcessId + 1] = "WaveLab13";
            if (Volatile.Read(ref secondProcess))
                processes[Environment.ProcessId + 2] = "WaveLab12";
            return processes;
        });
        Task open = test.Bridge.OpenWaveLabAsync();
        // Including open in the race makes the old single-check behavior fail immediately.
        Assert.Same(clock.PollScheduled.Task, await Task.WhenAny(clock.PollScheduled.Task, open).WaitAsync(HostFixture.Limit));
        Assert.Equal(WaveLabOpening.Starting, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(1, Volatile.Read(ref checks));
        Assert.Equal(0, instance.Verifies);
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(true));
        Assert.Equal(0, instance.Disposals);

        if (next == "stop")
            await test.Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        if (next == "second_process")
            Volatile.Write(ref secondProcess, true);
        clock.Advance(TimeSpan.FromMilliseconds(next == "deadline" ? 100 : 250));
        await open.WaitAsync(HostFixture.Limit);
        Assert.Equal(1, test.Factories);
        Assert.Equal(1, instance.Activations);
        Assert.Equal(expectedChecks, Volatile.Read(ref checks));
        Assert.Equal(next == "ready" ? 1 : 0, instance.Verifies);
        if (next == "stop")
            Assert.Equal(1, instance.Disposals);
        else if (next == "ready")
            Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
        else
        {
            Assert.Equal(SessionState.ReconciliationRequired, test.Bridge.Read().Status.State);
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(test.Bridge.Read().Open).Error);
            Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
            if (next is "error" or "deadline")
            {
                var report = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
                var proof = Assert.IsType<StartProofFinding>(report.Readiness?.StartProof);
                Assert.Equal("Readiness", proof.Failure.Step.ToString());
                Assert.Equal(StartProofStatus.Unavailable, proof.Failure.Status);
                Assert.Equal(next == "error" ? PlatformErrors.AccessDenied : (int?)null, proof.Failure.HResult);
                Assert.Equal(expectedChecks, proof.Attempt);
            }
            Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
            Assert.Equal(0, instance.Disposals);
            await test.Bridge.OpenWaveLabAsync().WaitAsync(HostFixture.Limit);
            Assert.Equal(1, test.Factories);
            Assert.Equal(1, instance.Activations);
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public async Task IncompleteCensusWaitsForRecoveryOrTheOriginalDeadline(bool afterReady, bool expires, bool throws)
    {
        var clock = new PollClock();
        var instance = new LifetimeHost();
        int scans = 0;
        await using var test = await LifetimeFixture.StartAsync([instance], clock: clock, readProcesses: () =>
        {
            var processes = new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess };
            if (instance.Activations == 0)
                return processes;
            if (throws)
                throw new System.Runtime.InteropServices.COMException("private fixture path", PlatformErrors.AccessDenied);
            if (expires || ++scans == (afterReady ? 2 : 1))
                processes.Clear();
            return processes;
        });

        Task open = test.Bridge.OpenWaveLabAsync();
        Assert.Same(clock.PollScheduled.Task, await Task.WhenAny(clock.PollScheduled.Task, open).WaitAsync(HostFixture.Limit));
        Assert.Equal(0, instance.Verifies);
        clock.Advance(TimeSpan.FromMilliseconds(250));
        if (expires)
        {
            Assert.Same(clock.SecondPollScheduled.Task, await Task.WhenAny(clock.SecondPollScheduled.Task, open).WaitAsync(HostFixture.Limit));
            clock.ExpireStart();
        }
        await open.WaitAsync(HostFixture.Limit);

        Assert.Equal(1, instance.Activations);
        Assert.Equal(expires ? 0 : 1, instance.Verifies);
        if (expires)
        {
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(test.Bridge.Read().Open).Error);
            var report = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
            Assert.Equal(new StartProofFinding(new(StartProofStep.Census, StartProofStatus.Unavailable,
                throws ? PlatformErrors.AccessDenied : null), 2, 250), report.Readiness?.StartProof);
        }
        else
            Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProofUnavailableAtTransferRetriesWithinTheSameBinding(bool withCode)
    {
        var clock = new PollClock();
        var instance = new LifetimeHost();
        var expected = new StartProofFailure(StartProofStep.Attach, StartProofStatus.Unavailable,
            withCode ? PlatformErrors.AccessDenied : null);
        instance.ReadProof = () =>
        {
            if (instance.Verifies != 1)
                return new(instance.Version, instance.Process);
            clock.Advance(TimeSpan.FromMilliseconds(30));
            if (withCode)
                throw new StartProofException(expected);
            return null;
        };
        await using var test = await LifetimeFixture.StartAsync([instance], clock: clock);
        Task open = test.Bridge.OpenWaveLabAsync();
        Assert.Same(clock.PollScheduled.Task, await Task.WhenAny(clock.PollScheduled.Task, open).WaitAsync(HostFixture.Limit));
        var pending = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
        Assert.Equal(new StartProofFinding(expected, 1, 30), pending.Readiness?.StartProof);
        Assert.Equal(SessionState.Connecting, pending.Readiness?.State);
        Assert.Null(pending.Readiness?.WaveLabVersion);
        clock.Advance(TimeSpan.FromMilliseconds(250));
        await open.WaitAsync(HostFixture.Limit);
        Assert.Equal(1, test.Factories);
        Assert.Equal(1, instance.Activations);
        Assert.Equal(2, instance.Verifies);
        Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
    }

    [Theory]
    [InlineData(StartProofStatus.Unavailable)]
    [InlineData(StartProofStatus.Conflict)]
    [InlineData(StartProofStatus.Exited)]
    public async Task NotReadyStillPublishesTheFailureOfItsOwnBinding(StartProofStatus status)
    {
        var clock = new PollClock();
        var expected = new StartProofFailure(StartProofStep.Callback, status, PlatformErrors.AccessDenied);
        int checks = 0;
        var instance = new LifetimeHost
        {
            ReadReady = () => new(PlatformErrors.Success, Interlocked.Increment(ref checks) > 1, default),
            ProofFailure = expected,
        };
        await using var test = await LifetimeFixture.StartAsync([instance], clock: clock);
        Task open = test.Bridge.OpenWaveLabAsync();
        if (status == StartProofStatus.Unavailable)
            Assert.Same(clock.PollScheduled.Task, await Task.WhenAny(clock.PollScheduled.Task, open).WaitAsync(HostFixture.Limit));
        else
            Assert.Same(open, await Task.WhenAny(clock.PollScheduled.Task, open).WaitAsync(HostFixture.Limit));
        Assert.Equal(0, instance.Verifies);
        var report = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
        Assert.Equal(new StartProofFinding(expected, 1, 0), report.Readiness?.StartProof);
        instance.ProofFailure = null;
        clock.Advance(TimeSpan.FromMilliseconds(250));
        await open.WaitAsync(HostFixture.Limit);
        Assert.Equal(status == StartProofStatus.Unavailable ? 2 : 1, checks);
        Assert.Equal(status == StartProofStatus.Unavailable ? WaveLabOpening.Connected : WaveLabOpening.Unknown,
            test.Bridge.Read().WaveLabOpening);
        Assert.Equal(1, instance.Activations);
    }

    [Fact]
    public async Task ReadyWithUnavailableEvidenceWaitsEvenWhenVerifyCouldSucceedAndTheNextStartClearsHistory()
    {
        var clock = new PollClock();
        var expected = new StartProofFailure(StartProofStep.Callback, StartProofStatus.Unavailable);
        var first = new LifetimeHost { ProofFailure = expected };
        var second = new LifetimeHost(pauseActivation: true);
        await using var test = await LifetimeFixture.StartAsync([first, second], clock: clock);

        var open = test.Bridge.OpenWaveLabAsync();
        Assert.Same(clock.PollScheduled.Task, await Task.WhenAny(clock.PollScheduled.Task, open).WaitAsync(HostFixture.Limit));
        Assert.Equal(0, first.Verifies);
        first.ProofFailure = null;
        clock.Advance(TimeSpan.FromMilliseconds(250));
        await open.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(1, first.Verifies);
        var ready = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
        Assert.Equal(new StartProofFinding(expected, 1, 0), ready.Readiness?.StartProof);

        first.Process.State = WaveLabProcessState.Exited;
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.Closed);
        var reopen = test.Bridge.OpenWaveLabAsync();
        await second.Entered.Task.WaitAsync(HostFixture.Limit);
        var connecting = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
        Assert.Equal(SessionState.Connecting, connecting.Readiness?.State);
        Assert.Null(connecting.Readiness?.StartProof);
        second.ReleaseActivation();
        await reopen.WaitAsync(HostFixture.Limit);
    }

    [Theory]
    [InlineData(PlatformErrors.Success)]
    [InlineData(PlatformErrors.AccessDenied)]
    public async Task ABindingConflictWinsOverAnUnreadableCensusAndTheReplyCode(int result)
    {
        var expected = new StartProofFailure(StartProofStep.SecondSample, StartProofStatus.Conflict);
        bool readyCalled = false;
        var instance = new LifetimeHost
        {
            ProofFailure = expected,
            ReadReady = () =>
            {
                Volatile.Write(ref readyCalled, true);
                return new(result, true, default);
            },
        };
        await using var test = await LifetimeFixture.StartAsync([instance], readProcesses: () => Volatile.Read(ref readyCalled)
            ? new Dictionary<int, string>()
            : new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess });
        await test.Bridge.OpenWaveLabAsync().WaitAsync(HostFixture.Limit);

        Assert.True(Volatile.Read(ref readyCalled));
        Assert.Equal(0, instance.Verifies);
        Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(test.Bridge.Read().Open).Error);
        var report = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
        Assert.Equal(new StartProofFinding(expected, 1, 0), report.Readiness?.StartProof);
        var connect = Assert.Single(report.Capabilities, item => item.Name == CapabilityName.Connect);
        Assert.Equal(ErrorCode.VerificationFailed, connect.Block?.Reason);
    }

    [Fact]
    public async Task ACompleteProofArrivingAfterTheDeadlineIsDisposedWithoutAttachment()
    {
        var clock = new PollClock();
        var instance = new LifetimeHost();
        instance.ReadProof = () =>
        {
            clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
            return new(instance.Version, instance.Process);
        };
        await using var test = await LifetimeFixture.StartAsync([instance], clock: clock);
        await test.Bridge.OpenWaveLabAsync().WaitAsync(HostFixture.Limit);

        Assert.Equal(1, instance.Activations);
        Assert.Equal(1, instance.Verifies);
        Assert.Equal(1, instance.Process.Disposals);
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(test.Bridge.Read().Open).Error);
    }

    internal sealed class PollClock : TimeProvider
    {
        private readonly ManualClock clock = new();
        private readonly ManualClock poll = new();
        private readonly long origin;
        private int scheduled;
        public PollClock() => origin = clock.GetTimestamp();
        public TaskCompletionSource PollScheduled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondPollScheduled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override long TimestampFrequency => clock.TimestampFrequency;
        public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();
        public override long GetTimestamp() => clock.GetTimestamp();
        public void Advance(TimeSpan duration)
        {
            clock.Advance(duration);
            poll.Advance(duration);
        }
        public void ExpireStart() => clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit - clock.GetElapsedTime(origin));
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != TimeSpan.FromMilliseconds(250))
                return clock.CreateTimer(callback, state, dueTime, period);
            var timer = poll.CreateTimer(callback, state, dueTime, period);
            if (Interlocked.Increment(ref scheduled) == 1)
                PollScheduled.TrySetResult();
            else
                SecondPollScheduled.TrySetResult();
            return timer;
        }
    }
}
