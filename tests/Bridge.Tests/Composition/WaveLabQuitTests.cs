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
        instance.Process.State = WaveLabProcessState.Exited;
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));
        await test.Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        Assert.Equal(1, instance.Disposals);
    }

    [Fact]
    public async Task StopAlsoDisposesTheProofForAnOrdinarilyReleasedHost()
    {
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        await test.Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        Assert.True(instance.Completion.IsCompletedSuccessfully);
        Assert.Equal(1, instance.Process.Disposals);
        Assert.NotEqual(WaveLabOpening.ReleaseUnconfirmed, test.Bridge.Read().WaveLabOpening);
    }
}
