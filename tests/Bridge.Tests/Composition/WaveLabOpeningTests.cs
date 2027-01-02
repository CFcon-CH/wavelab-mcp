using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class WaveLabOpeningTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ButtonAndConnectShareOneExplicitStart(bool buttonFirst)
    {
        var instance = new LifetimeHost(pauseActivation: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        Assert.Equal(WaveLabOpening.CanOpen, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(0, test.Factories);
        Assert.Equal(ErrorCode.StartForbidden, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect(false))));
        var request = LifetimeFixture.Connect();
        Task open;
        if (buttonFirst)
            open = test.Bridge.OpenWaveLabAsync();
        else
        {
            Assert.Equal("connecting", LifetimeFixture.State(await test.SendAsync(request)));
            open = Task.CompletedTask;
        }
        await instance.Entered.Task.WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabOpening.Starting, test.Bridge.Read().WaveLabOpening);
        if (buttonFirst)
            Assert.Equal(ErrorCode.NotReady, HostFixture.CodeOf(await test.SendAsync(request)));
        else
            Assert.Equal("connecting", LifetimeFixture.State(await test.SendAsync(request)));
        var secondClick = test.Bridge.OpenWaveLabAsync();
        instance.ReleaseActivation();
        await Task.WhenAll(open, secondClick).WaitAsync(HostFixture.Limit);
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.Connected);
        Assert.Equal("ready", LifetimeFixture.State(await test.SendAsync(LifetimeFixture.Connect())));
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, test.Factories);
        Assert.Equal(1, instance.Activations);
        Assert.Equal(1, instance.Verifies);
    }

    [Fact]
    public async Task ProfileRefusalPreventsCreationEvenWithAFactory()
    {
        await using var test = await LifetimeFixture.StartAsync([new()], ErrorCode.ProfileMismatch);
        Assert.Equal(WaveLabOpening.Unavailable, test.Bridge.Read().WaveLabOpening);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(ErrorCode.ProfileMismatch, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
        Assert.Equal(0, test.Factories);
    }

    [Fact]
    public async Task ConnectChecksTheHandleAgainImmediatelyBeforeReturningReady()
    {
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        int samples = 0;
        instance.Process.Sample = () => Interlocked.Increment(ref samples) == 1
            ? WaveLabProcessState.Visible : WaveLabProcessState.Exited;
        Assert.Equal(ErrorCode.NotReady, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
        Assert.Equal(1, test.Factories);
    }

    [Fact]
    public async Task OpenJournalOrderPreventsActivation()
    {
        await using var test = await LifetimeFixture.StartAsync([new()], openOrder: true);
        Assert.Equal(WaveLabOpening.Blocked, test.Bridge.Read().WaveLabOpening);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(ErrorCode.PredecessorUnresolved, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
        Assert.Equal(0, test.Factories);
    }

    [Fact]
    public async Task ExitInvalidatesCachedReadyAndReopenWaitsForOldThreadThenProvesNewBinding()
    {
        var first = new LifetimeHost(pauseTermination: true);
        var second = new LifetimeHost { Version = new(13, 1) };
        await using var test = await LifetimeFixture.StartAsync([first, second]);
        await test.Bridge.OpenWaveLabAsync();
        var old = LifetimeFixture.Connect();
        Assert.Equal("ready", LifetimeFixture.State(await test.SendAsync(old)));
        first.Process.State = WaveLabProcessState.Exited;
        Assert.Equal(SessionState.Disconnected, (Assert.IsType<StatusReport>(await test.SendAsync(new StatusRequest(Guid.NewGuid())))).Status.State);
        var diagnosis = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
        Assert.Null(diagnosis.Readiness!.WaveLabVersion);
        Assert.Equal(WaveLabOpening.RestartRequired, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await test.SendAsync(old)));
        await test.Bridge.OpenWaveLabAsync();
        await first.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        Assert.Equal(1, test.Factories);
        Assert.Equal(0, second.Activations);
        first.EndThread();
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.Closed);
        Assert.Equal(0, second.Activations);
        await test.Bridge.OpenWaveLabAsync().WaitAsync(HostFixture.Limit);
        Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(second.Version, Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid()))).Readiness!.WaveLabVersion);
        Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await test.SendAsync(old)));
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, first.Process.Disposals);
        Assert.Equal(1, first.Verifies);
        Assert.Equal(1, second.Verifies);
    }

    [Fact]
    public async Task UnknownProofInvalidatesReadyWithoutReusingOrReplacingTheBinding()
    {
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        var cached = LifetimeFixture.Connect();
        Assert.Equal("ready", LifetimeFixture.State(await test.SendAsync(cached)));
        instance.Process.State = WaveLabProcessState.Unknown;
        Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await test.SendAsync(cached)));
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        instance.Process.State = WaveLabProcessState.Visible;
        Assert.Equal(ErrorCode.NotReady, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, test.Factories);
    }

    [Theory]
    [InlineData(WaveLabProcessState.Unknown)]
    [InlineData(WaveLabProcessState.Exited)]
    public async Task InvalidProofCannotPublishReady(WaveLabProcessState state)
    {
        var instance = new LifetimeHost();
        instance.Process.State = state;
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        var snapshot = test.Bridge.Read();
        Assert.Equal(SessionState.ReconciliationRequired, snapshot.Status.State);
        Assert.Equal(state == WaveLabProcessState.Exited ? WaveLabOpening.RestartRequired : WaveLabOpening.Unknown, snapshot.WaveLabOpening);
        Assert.Single(snapshot.Open);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, test.Factories);
    }

    [Fact]
    public async Task ExitBetweenProofAndPublicationCannotSettleOrPublishReady()
    {
        int samples = 0;
        var instance = new LifetimeHost();
        instance.Process.Sample = () => Interlocked.Increment(ref samples) == 1
            ? WaveLabProcessState.Visible : WaveLabProcessState.Exited;
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        Assert.True(samples > 1);
        var snapshot = test.Bridge.Read();
        Assert.Equal(SessionState.ReconciliationRequired, snapshot.Status.State);
        Assert.Single(snapshot.Open);
        var diagnosis = Assert.IsType<DiagnosticsReport>(await test.SendAsync(new DiagnosticsRequest(Guid.NewGuid())));
        Assert.Null(diagnosis.Readiness!.WaveLabVersion);
    }

    [Fact]
    public async Task EndOfTheStaWhileTheProcessLivesInvalidatesReadyButDoesNotPermitReopen()
    {
        var instance = new LifetimeHost();
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        instance.EndThread();
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(ErrorCode.NotReady, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
        Assert.Equal(1, test.Factories);
    }

    [Fact]
    public async Task CleanupTimeoutPermanentlyDisablesReopenEvenIfTheOldThreadLaterEnds()
    {
        var instance = new LifetimeHost(pauseTermination: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        await test.Bridge.OpenWaveLabAsync();
        instance.Process.State = WaveLabProcessState.Exited;
        await test.Bridge.OpenWaveLabAsync();
        await instance.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        test.Host.Clock.Advance(DeadlineTable.Get(DeadlineKind.Verification).Limit);
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.ReleaseUnconfirmed);
        instance.EndThread();
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, test.Factories);
        Assert.Equal(1, instance.Disposals);
    }

    [Fact]
    public async Task ReopenRunsTheProcessGuardAgainAfterOldThreadEnds()
    {
        var instance = new LifetimeHost(pauseTermination: true);
        bool otherWaveLab = false;
        await using var test = await LifetimeFixture.StartAsync([instance], readProcesses: () =>
        {
            var processes = new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess };
            if (Volatile.Read(ref otherWaveLab))
                processes[Environment.ProcessId + 1] = "WaveLab13";
            return processes;
        });
        await test.Bridge.OpenWaveLabAsync();
        instance.Process.State = WaveLabProcessState.Exited;
        await test.Bridge.OpenWaveLabAsync();
        await instance.DisposeRequested.Task.WaitAsync(HostFixture.Limit);
        Volatile.Write(ref otherWaveLab, true);
        instance.EndThread();
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.Closed);
        Assert.Equal("connecting", LifetimeFixture.State(await test.SendAsync(LifetimeFixture.Connect())));
        await HostFixture.UntilAsync(() => test.Bridge.Read().LastFailure?.Code == ErrorCode.WaveLabAlreadyRunning);
        Assert.Equal(1, test.Factories);
        Assert.Equal(ErrorCode.WaveLabAlreadyRunning, test.Bridge.Read().LastFailure?.Code);
    }
}
