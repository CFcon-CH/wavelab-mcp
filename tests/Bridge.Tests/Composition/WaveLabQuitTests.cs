using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class WaveLabQuitTests
{
    [Fact]
    public async Task QuitWithoutWaveLabClosesAdmissionBeforeReturning()
    {
        await using var test = await LifetimeFixture.StartAsync([new()]);
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(ErrorCode.NotDispatched, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
        Assert.Equal(0, test.Factories);
    }

    [Fact]
    public async Task VisibleAndStartingWaveLabAreProtectedEvenFromForce()
    {
        var instance = new LifetimeHost(pauseActivation: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        var open = test.Bridge.OpenWaveLabAsync();
        await instance.Entered.Task.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(true));
        instance.ReleaseActivation();
        await open.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(true));
    }

    [Theory]
    [InlineData(WaveLabProcessState.Hidden)]
    [InlineData(WaveLabProcessState.Unknown)]
    public async Task ForceRequiresAnOfferAndIsRecheckedWhenWaveLabBecomesVisible(WaveLabProcessState state)
    {
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        instance.Process.State = state;
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
        instance.Process.State = WaveLabProcessState.Visible;
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(true));
        instance.Process.State = state;
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(true));
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(true));
    }

    [Fact]
    public async Task OldForceOfferCannotApproveAReplacementThatIsStartingOrHidden()
    {
        var first = new LifetimeHost();
        var second = new LifetimeHost(pauseActivation: true);
        await using var test = await LifetimeFixture.StartAsync([first, second]);
        await test.Bridge.OpenWaveLabAsync();
        first.Process.State = WaveLabProcessState.Hidden;
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
        first.Process.State = WaveLabProcessState.Exited;
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.Closed);
        var reopen = test.Bridge.OpenWaveLabAsync();
        await second.Entered.Task.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(true));
        second.Process.State = WaveLabProcessState.Hidden;
        second.ReleaseActivation();
        await reopen.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(true));
    }

    [Fact]
    public async Task ExitAllowsQuitWithoutWaitingForOldThreadAndShutdownHasABound()
    {
        var instance = new LifetimeHost(pauseTermination: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        instance.Process.State = WaveLabProcessState.Exited;
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));
        var stop = test.Bridge.StopAsync();
        await instance.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        Assert.False(stop.IsCompleted);
        test.Host.Clock.Advance(DeadlineTable.Get(DeadlineKind.Verification).Limit);
        await stop.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabOpening.ReleaseUnconfirmed, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(1, instance.Disposals);
        Assert.Equal(1, instance.Process.Disposals);
    }

    [Fact]
    public async Task QuitDuringRetirementOfAnExitedProcessFencesTheReplacement()
    {
        var instance = new LifetimeHost(pauseTermination: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        instance.Process.State = WaveLabProcessState.Exited;
        var reopen = test.Bridge.OpenWaveLabAsync();
        await instance.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));
        instance.EndThread();
        await reopen.WaitAsync(HostFixture.Limit);
        Assert.Equal(1, test.Factories);
    }

    [Fact]
    public async Task StoppingBeforeFactoryAdmissionPreventsItFromBeingCalled()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var allowCensus = new ManualResetEventSlim();
        await using var test = await LifetimeFixture.StartAsync([new()], readProcesses: () =>
        {
            entered.TrySetResult();
            Assert.True(allowCensus.Wait(HostFixture.Limit));
            return new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess };
        });
        Task start = test.Bridge.OpenWaveLabAsync();
        try
        {
            await entered.Task.WaitAsync(HostFixture.Limit);
            await test.Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        }
        finally { allowCensus.Set(); }
        await start.WaitAsync(HostFixture.Limit);
        Assert.Equal(0, test.Factories);
    }

    [Fact]
    public async Task ProofReturnedAfterShutdownIsDisposedAndNeverPublished()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var allowProof = new ManualResetEventSlim();
        var instance = new LifetimeHost();
        instance.ReadProof = () =>
        {
            entered.TrySetResult();
            Assert.True(allowProof.Wait(HostFixture.Limit));
            return new(instance.Version, instance.Process);
        };
        await using var test = await LifetimeFixture.StartAsync([instance]);
        Task start = test.Bridge.OpenWaveLabAsync();
        try
        {
            await entered.Task.WaitAsync(HostFixture.Limit);
            await test.Bridge.StopAsync().WaitAsync(HostFixture.Limit);
            Assert.Equal(0, instance.Process.Disposals);
        }
        finally { allowProof.Set(); }
        await start.WaitAsync(HostFixture.Limit);
        Assert.Equal(1, instance.Process.Disposals);
    }

    [Fact]
    public async Task StopTimesOutButDisposesALateFactoryResultWithoutActivatingIt()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var continueFactory = new ManualResetEventSlim();
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance], beforeCreate: () =>
        {
            entered.TrySetResult();
            Assert.True(continueFactory.Wait(HostFixture.Limit));
        });
        Task start = test.Bridge.OpenWaveLabAsync();
        try
        {
            await entered.Task.WaitAsync(HostFixture.Limit);
            Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
            Task stop = test.Bridge.StopAsync();
            test.Host.Clock.Advance(DeadlineTable.Get(DeadlineKind.Verification).Limit);
            await stop.WaitAsync(HostFixture.Limit);
            Assert.Equal(WaveLabOpening.ReleaseUnconfirmed, test.Bridge.Read().WaveLabOpening);
        }
        finally { continueFactory.Set(); }
        await instance.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        await start.WaitAsync(HostFixture.Limit);
        Assert.Equal(0, instance.Activations);
    }

    [Fact]
    public async Task ListenerFailureDoesNotReleaseVisibleWaveLab()
    {
        var failed = new TaskCompletionSource<ErrorCode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance], listener: () => failed.Task);
        await test.Bridge.OpenWaveLabAsync();
        failed.SetException(new IOException());
        await HostFixture.UntilAsync(() => !test.Bridge.Read().Listening);
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
        Assert.Equal(0, instance.Disposals);
        using var contender = test.Host.Parts().Ownership;
        Assert.Equal(ErrorCode.SessionInUse, contender.Acquire());
        instance.Process.State = WaveLabProcessState.Exited;
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));
        await test.Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        Assert.Equal(1, instance.Disposals);
        Assert.Null(contender.Acquire());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopReleasesTheHostEvenIfDroppingTheObservationFails(bool dropFails)
    {
        var instance = new LifetimeHost();
        if (dropFails)
            instance.Process.BeforeDispose = () => throw new IOException();
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        await test.Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        Assert.True(instance.Completion.IsCompletedSuccessfully);
        Assert.Equal(1, instance.Process.Disposals);
        Assert.NotEqual(WaveLabOpening.ReleaseUnconfirmed, test.Bridge.Read().WaveLabOpening);
    }
}
