using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Tests.Ownership;

namespace WaveLab.Mcp.Session.Tests.Release;

/// <summary>An order without an effect, like connect. Process numbers and lists come from test doubles.</summary>
public sealed class NoEffectReleaseTests : IAsyncLifetime
{
    private TempFolders temp = null!;

    public async Task InitializeAsync() => temp = await TempFolders.SetUpAsync();

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheSessionIsFreeButTheOrderStaysUnknownAndIsNeverRepeated(int processes)
    {
        LeaveFailedStart(processes);
        Guid operation;
        using (var bridge = Restart(7, 8))
        {
            operation = bridge.Journal.ReadOpen()[0].OperationId;

            Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ProveExecutionEndedAsync());
            Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Dispatch());
            Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ReconcileAsync(requestedInBridgeApp: true));

            // The comparison with WaveLab and the evidence of activations are not needed.
            Assert.Equal((1, 0, 0), (bridge.Counts, bridge.Reconciliation.Calls, bridge.Calls.Calls));
        }

        using var next = Restart();
        Assert.Null(next.Journal.FindBlock());
        Assert.Equal((3, ErrorCode.OutcomeUnknown), (next.Journal.Generation, next.Journal.ReadLast()!.Error));
        Assert.Equal(ErrorCode.VerificationFailed, next.Journal.ReadFinding()!.Error);
        Assert.Equal(ErrorCode.ResultNotAvailable, next.Dispatch(next.NewEntry(EffectClass.None) with { OperationId = operation }));
        Assert.Null(next.Dispatch(next.NewEntry(EffectClass.None)));
    }

    [Theory]
    [InlineData(null, ReleaseOutcome.ProcessesUnreadable)]
    [InlineData(1, ReleaseOutcome.WaveLabRunning)]
    public async Task OnlyTwoEmptyListsAreAProof(int? running, ReleaseOutcome expected)
    {
        LeaveFailedStart(processes: 0);
        using var bridge = Restart();
        bridge.WaveLabCount = running;

        Assert.Equal(expected, await bridge.Release.ProveExecutionEndedAsync());
        await bridge.AssertNothingRunsAsync(ErrorCode.PredecessorUnresolved);
    }

    [Fact]
    public async Task TheRecordedBridgeMustBeGoneBeforeTheListsCount()
    {
        LeaveFailedStart(processes: 0);
        using var bridge = new BridgeRun(temp.Folders);

        Assert.Equal(ReleaseOutcome.BridgeEndNotProven, await bridge.Release.ProveExecutionEndedAsync());
        Assert.Equal(0, bridge.Counts);
        await bridge.AssertNothingRunsAsync(ErrorCode.PredecessorUnresolved);
    }

    /// <summary>A reused number looks the same as the old process. Each recorded number counts, not only the first.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EveryRecordedWaveLabMustBeGone(int processes)
    {
        LeaveFailedStart(processes);
        using var bridge = processes == 1 ? Restart() : Restart(7);

        Assert.Equal(ReleaseOutcome.WaveLabEndNotProven, await bridge.Release.ProveExecutionEndedAsync());
        await bridge.AssertNothingRunsAsync(ErrorCode.PredecessorUnresolved);
    }

    [Fact]
    public async Task AnEndBetweenTheTwoEntriesIsFinishedByTheNextCheck()
    {
        LeaveFailedStart(processes: 0);
        using (var bridge = Restart())
            Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ProveExecutionEndedAsync());

        using var next = Restart();
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Journal.FindBlock());
        Assert.Equal(ReleaseOutcome.NotAllowed, await next.Release.ProveExecutionEndedAsync());
        Assert.Equal(ReleaseOutcome.Stored, await next.Release.ReconcileAsync(requestedInBridgeApp: true));
        Assert.Null(next.Journal.FindBlock());
    }

    /// <summary>What the second test left: the start failed its check and the bridge ended.</summary>
    private void LeaveFailedStart(int processes)
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch(bridge.NewEntry(EffectClass.None)));
        for (int i = 0; i < processes; i++)
            Assert.Null(bridge.Identify(BridgeRun.WaveLab with { Id = 7 + i }));
        Assert.Null(bridge.Check(effect: false, ErrorCode.VerificationFailed));
    }

    private BridgeRun Restart(params int[] absent)
    {
        var bridge = new BridgeRun(temp.Folders);
        bridge.Platform.AbsentProcesses.UnionWith([BridgeRun.Bridge.Id, .. absent]);
        return bridge;
    }
}
