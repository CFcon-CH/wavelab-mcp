using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

/// <summary>The end of WaveLab without a process proof, once while the bridge runs and once for the check of the block.</summary>
public sealed class WaveLabAbsenceTests
{
    private readonly ProcessList processes = new();

    [Theory]
    [InlineData("WaveLab13")]
    [InlineData("WaveLab Startup")]
    [InlineData(null)]
    public async Task ARunningProgramOrAnUnreadableListIsNoEnd(string? program)
    {
        await using var test = await FailStartAsync();
        Show(program);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
            test.Host.Clock.Advance(WaveLabAbsence.Gap);
        }
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
    }

    [Theory]
    [InlineData("WaveLab13")]
    [InlineData(null)]
    public async Task EveryOtherListBetweenTwoEmptyOnesStartsAnew(string? program)
    {
        await using var test = await FailStartAsync();
        processes.Show();
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        test.Host.Clock.Advance(WaveLabAbsence.Gap / 2);
        Show(program);
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        processes.Show();
        test.Host.Clock.Advance(WaveLabAbsence.Gap / 2);
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        test.Host.Clock.Advance(WaveLabAbsence.Gap - TimeSpan.FromTicks(1));
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
        test.Host.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));
    }

    [Fact]
    public async Task EmptyListsDuringTheStartDoNotCount()
    {
        var instance = new LifetimeHost(pauseActivation: true) { BeforeActivationReturn = processes.ShowConflict };
        await using var test = await LifetimeFixture.StartAsync([instance], readProcesses: processes.Read);
        Task open = test.Bridge.OpenWaveLabAsync();
        await instance.Entered.Task.WaitAsync(HostFixture.Limit);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(WaveLabOpening.Starting, test.Bridge.Read().WaveLabOpening);
            Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
            test.Host.Clock.Advance(WaveLabAbsence.Gap);
        }
        instance.ReleaseActivation();
        await open.WaitAsync(HostFixture.Limit);
        processes.Show();
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        test.Host.Clock.Advance(WaveLabAbsence.Gap);
        Assert.Equal(WaveLabOpening.RestartRequired, test.Bridge.Read().WaveLabOpening);
    }

    [Fact]
    public async Task EmptyListsDoNotCountWhileTheStartWaitsForReadiness()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var instance = new LifetimeHost
        {
            ReadReady = () =>
            {
                asked.TrySetResult();
                return new(PlatformErrors.Success, false, default);
            },
        };
        await using var test = await LifetimeFixture.StartAsync([instance], readProcesses: processes.Read);
        Task open = test.Bridge.OpenWaveLabAsync();
        await asked.Task.WaitAsync(HostFixture.Limit);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
            test.Host.Clock.Advance(WaveLabAbsence.Gap);
        }
        test.Host.Clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
        await open.WaitAsync(HostFixture.Limit);
    }

    /// <summary>The deadline ends the order, not the call. WaveLab can still appear until the call itself has returned.</summary>
    [Fact]
    public async Task EmptyListsDoNotCountWhileTheActivationOutlivesItsDeadline()
    {
        var instance = new LifetimeHost(pauseActivation: true);
        await using var test = await LifetimeFixture.StartAsync([instance], readProcesses: processes.Read);
        Task open = test.Bridge.OpenWaveLabAsync();
        await instance.Entered.Task.WaitAsync(HostFixture.Limit);
        test.Host.Clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
        await open.WaitAsync(HostFixture.Limit);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
            Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
            test.Host.Clock.Advance(WaveLabAbsence.Gap);
        }
        Assert.Equal(0, instance.Disposals);

        instance.ReleaseActivation();
        await HostFixture.UntilAsync(() =>
        {
            test.Host.Clock.Advance(WaveLabAbsence.Gap);
            return test.Bridge.Read().WaveLabOpening == WaveLabOpening.RestartRequired;
        });
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));
    }

    /// <summary>A host that stops waiting for its call answers with the default evidence, a returned call names its stage.</summary>
    [Theory]
    [InlineData(CallStage.Invocation, WaveLabOpening.Unknown, WaveLabQuit.OfferEmergencyExit)]
    [InlineData(CallStage.Activation, WaveLabOpening.RestartRequired, WaveLabQuit.Allowed)]
    public async Task AfterAnErrorTheListsCountOnlyIfTheActivationReturned(CallStage stage, WaveLabOpening opening, WaveLabQuit quit)
    {
        var instance = new LifetimeHost
        {
            ActivationReply = new(unchecked((int)0x80004005), false, default(PlatformCallEvidence) with { Stage = stage }),
        };
        await using var test = await LifetimeFixture.StartAsync([instance], readProcesses: processes.Read);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        test.Host.Clock.Advance(WaveLabAbsence.Gap);
        Assert.Equal(opening, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(quit, test.Bridge.RequestQuit(false));
    }

    [Fact]
    public void TheBindingPassesOrdersOnToItsHost()
    {
        var binding = new WaveLabBinding(new LifetimeHost(), () => null, () => null);
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "connect", EffectClass.None, default);
        Assert.Throws<NotSupportedException>(() => { _ = binding.Host.ExecuteAsync(order); });
    }

    [Fact]
    public async Task TheSnapshotCarriesThePublishedFinding()
    {
        await using var test = await FailStartAsync();
        var shown = test.Bridge.Read();
        Assert.Equal((ErrorCode.OutcomeUnknown, ErrorCode.VerificationFailed), (Assert.Single(shown.Open).Error, shown.OpenFinding));
    }

    [Theory]
    [InlineData("WaveLab13", BlockCheck.WaveLabRunning)]
    [InlineData("WaveLab Startup", BlockCheck.WaveLabRunning)]
    [InlineData(null, BlockCheck.ProcessesUnreadable)]
    public async Task TheCheckNamesWhatTheFirstListShows(string? program, BlockCheck expected)
    {
        using var fixture = await LeaveOpenOrderAsync();
        Show(program);
        Assert.Equal(expected, await CheckOnceAsync(fixture, processes.Read));
    }

    [Theory]
    [InlineData("WaveLab13", BlockCheck.WaveLabRunning)]
    [InlineData(null, BlockCheck.ProcessesUnreadable)]
    public async Task OneEmptyListIsNotEnoughForTheCheck(string? program, BlockCheck expected)
    {
        using var fixture = await LeaveOpenOrderAsync();
        int lists = 0;
        Assert.Equal(expected, await CheckOnceAsync(fixture, () =>
        {
            if (Interlocked.Increment(ref lists) == 2)
                Show(program);
            return processes.Read();
        }));
        Assert.Equal(2, lists);
    }

    [Theory]
    [InlineData(4710, BlockCheck.BridgeEndNotProven)]
    [InlineData(4712, BlockCheck.WaveLabEndNotProven)]
    public async Task ANumberInUseIsNoEnd(int number, BlockCheck expected)
    {
        using var fixture = await LeaveOpenOrderAsync();
        fixture.UsedNumbers.Add(number);
        Assert.Equal(expected, await CheckOnceAsync(fixture, processes.Read));
    }

    [Fact]
    public async Task AnOrderWithAnotherEffectStaysBlocked()
    {
        using var fixture = await LeaveOpenOrderAsync(EffectClass.HelperDocument);
        Assert.Equal(BlockCheck.EndNotProven, await CheckOnceAsync(fixture, processes.Read));
    }

    [Fact]
    public async Task AFailureBetweenTheTwoEntriesIsFinishedAfterARestart()
    {
        using var fixture = await LeaveOpenOrderAsync();
        int renames = 0;
        fixture.RenameOverride = (source, target) =>
        {
            if (++renames == 2)
                return Session.Ownership.RenameOutcome.Failed;
            File.Move(source, target);
            return Session.Ownership.RenameOutcome.Done;
        };
        Assert.Equal(BlockCheck.NotStored, await CheckOnceAsync(fixture, processes.Read));
        Assert.Equal(BlockCheck.Released, await CheckOnceAsync(fixture, processes.Read, BlockScope.None));
    }

    private void Show(string? program)
    {
        if (program is null)
            processes.Fail();
        else
            processes.Show(program);
    }

    private async Task<LifetimeFixture> FailStartAsync()
    {
        var instance = new LifetimeHost { BeforeActivationReturn = processes.ShowConflict };
        var test = await LifetimeFixture.StartAsync([instance], readProcesses: processes.Read);
        await test.Bridge.OpenWaveLabAsync();
        return test;
    }

    /// <summary>The old bridge had the number 4710 and recorded WaveLab as 4712.</summary>
    private static async Task<HostFixture> LeaveOpenOrderAsync(EffectClass effect = EffectClass.None)
    {
        var fixture = new HostFixture { ProcessesAbsent = true };
        await fixture.LeaveOpenOrderAsync(effect);
        return fixture;
    }

    /// <summary>One bridge with the evidence of the product, from its start to its end.</summary>
    private static async Task<BlockCheck> CheckOnceAsync(HostFixture fixture, Func<IReadOnlyDictionary<int, string>> readProcesses,
        BlockScope left = BlockScope.Session)
    {
        var host = new BridgeHost(fixture.Parts() with
        {
            ReadProcesses = readProcesses,
            Activations = null,
            Reconciliation = new NoReconciliation(),
        });
        var check = Task.Run(host.CheckBlockAsync);
        await HostFixture.UntilAsync(() =>
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            return check.IsCompleted;
        });
        Assert.Equal(left, host.Read().Status.Block);
        await host.StopAsync();
        return await check;
    }
}
