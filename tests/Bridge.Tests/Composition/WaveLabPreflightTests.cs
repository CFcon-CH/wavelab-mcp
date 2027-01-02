using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class WaveLabPreflightTests
{
    [Fact]
    public async Task ActivationReplyFromAnEndedStaDoesNotDispatchReadiness()
    {
        var instance = new LifetimeHost();
        instance.BeforeActivationReturn = instance.EndThread;
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(0, instance.Verifies);
        Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(test.Bridge.Read().Open).Error);
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
    }

    [Fact]
    public async Task NativeReadinessWithoutProcessProofCannotSettle()
    {
        var instance = new LifetimeHost { ReadProof = () => null };
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, instance.Verifies);
        Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(test.Bridge.Read().Open).Error);
    }

    [Fact]
    public async Task WithoutABindingFactoryAnOtherwiseQualifiedProfileCannotStart()
    {
        using var test = new HostFixture();
        await test.SetUpAsync();
        var parts = test.Parts() with { Capabilities = new CapabilityRegistry() };
        var bridge = new BridgeHost(ConnectionTools.RegisterLifecycle(parts, null, null));
        try
        {
            Assert.Equal(WaveLabOpening.Unavailable, bridge.Read().WaveLabOpening);
            await bridge.OpenWaveLabAsync();
            Guid client = Guid.NewGuid();
            test.Reports.Began(client);
            Assert.Equal(ErrorCode.ProfileMismatch, HostFixture.CodeOf(await test.SendAsync(client, LifetimeFixture.Connect())));
            test.Reports.Ended(client);
        }
        finally { await bridge.StopAsync(); }
    }

    [Fact]
    public async Task AnAlreadyEndedStaIsNotActivatedAndDoesNotBlockAnExplicitRetry()
    {
        var ended = new LifetimeHost();
        ended.EndThread();
        var next = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([ended, next]);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(0, ended.Activations);
        Assert.Equal(WaveLabOpening.CanOpen, test.Bridge.Read().WaveLabOpening);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, next.Activations);
    }

    [Fact]
    public async Task UnwritableOutcomeDoesNotReportReadyToTheButton()
    {
        var instance = new LifetimeHost(pauseActivation: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        Task attempt = test.Bridge.OpenWaveLabAsync();
        await instance.Entered.Task.WaitAsync(HostFixture.Limit);
        test.Host.BeforeFlush = () => throw new IOException();
        instance.ReleaseActivation();
        await attempt.WaitAsync(HostFixture.Limit);
        Assert.Equal(ErrorCode.JournalUnwritable, test.Bridge.Read().BlockReason);
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaveLabAppearingDuringFactoryCreationIsNeverActivated(bool hangs)
    {
        int samples = 0;
        var instance = new LifetimeHost(pauseTermination: hangs);
        await using var test = await LifetimeFixture.StartAsync([instance], readProcesses: () =>
        {
            var processes = new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess };
            if (Interlocked.Increment(ref samples) > 1)
                processes[Environment.ProcessId + 1] = "WaveLab13";
            return processes;
        });
        Task attempt = test.Bridge.OpenWaveLabAsync();
        await instance.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        if (hangs)
            test.Host.Clock.Advance(DeadlineTable.Get(DeadlineKind.Verification).Limit);
        await attempt.WaitAsync(HostFixture.Limit);
        var snapshot = test.Bridge.Read();
        Assert.Equal(0, instance.Activations);
        Assert.Empty(snapshot.Open);
        Assert.Equal(hangs ? WaveLabOpening.ReleaseUnconfirmed : WaveLabOpening.CanOpen, snapshot.WaveLabOpening);
        Assert.Equal(hangs ? ErrorCode.NotDispatched : ErrorCode.WaveLabAlreadyRunning, snapshot.LastFailure?.Code);
    }

    [Fact]
    public async Task FaultedStaReleaseNeverAuthorizesAnotherStart()
    {
        var instance = new LifetimeHost(pauseTermination: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        instance.Process.State = WaveLabProcessState.Exited;
        Assert.Equal(WaveLabOpening.RestartRequired, test.Bridge.Read().WaveLabOpening);
        await instance.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        instance.FailTermination();
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.ReleaseUnconfirmed);
        Assert.Equal(ErrorCode.NotReady, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
        Assert.Equal(1, test.Factories);
    }

    [Fact]
    public async Task FailedProcessReadCannotBeTreatedAsExit()
    {
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        instance.Process.Sample = () => throw new IOException();
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
        Assert.Equal(0, instance.Disposals);
    }
}
