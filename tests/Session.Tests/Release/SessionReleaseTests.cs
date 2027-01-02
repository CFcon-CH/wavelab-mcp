using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Tests.Ownership;

namespace WaveLab.Mcp.Session.Tests.Release;

/// <summary>Every proof comes from a test double. Neither S3 nor S9 is shown by these tests.</summary>
public sealed class SessionReleaseTests : IAsyncLifetime
{
    private TempFolders temp = null!;

    public async Task InitializeAsync()
    {
        temp = await TempFolders.SetUpAsync();
        using var bridge = new BridgeRun(temp.Folders);
        bridge.LeaveUnclear();
    }

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    private BridgeRun Restart()
    {
        var bridge = new BridgeRun(temp.Folders);
        bridge.EndOldProcesses();
        return bridge;
    }

    private async Task ProveEndAsync()
    {
        using var bridge = Restart();
        Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ProveExecutionEndedAsync());
    }

    [Fact]
    public async Task AProofOfTheEndAllowsNoNormalWork()
    {
        await ProveEndAsync();

        for (int restart = 0; restart < 2; restart++)
        {
            using var bridge = Restart();
            Assert.Equal(2, bridge.Journal.Generation);
            Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Dispatch());
            Assert.Equal(new OrderEvidence(true, false), Assert.Single(bridge.Journal.ReadOpen()).Evidence);
            Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Journal.ReadOpen()[0].Error);
            Assert.NotNull(bridge.Journal.ReadFinding());
            Assert.Equal(ReleaseOutcome.NotAllowed, await bridge.Release.ProveExecutionEndedAsync());
            Assert.Equal((0, 0, 0), (bridge.Dispatches, bridge.Reconciliation.Calls, bridge.Calls.Calls));
        }
    }

    [Fact]
    public async Task WithoutAnImplementedComparisonNothingIsCompared()
    {
        await ProveEndAsync();
        using var bridge = Restart();

        Assert.Equal(ReleaseOutcome.NotAvailable, await bridge.Release.ReconcileAsync(requestedInBridgeApp: true));
        Assert.Equal((0, 0), (bridge.Reconciliation.Calls, bridge.Calls.Calls));
    }

    [Fact]
    public async Task TheComparisonNeedsARequestInTheApp()
    {
        await ProveEndAsync();
        using var bridge = Restart();
        bridge.Reconciliation.IsAvailable = bridge.Reconciliation.EffectProven = true;

        Assert.Equal(ReleaseOutcome.NotAllowed, await bridge.Release.ReconcileAsync(requestedInBridgeApp: false));
        Assert.Equal(0, bridge.Reconciliation.Calls);
    }

    [Fact]
    public async Task AComparisonWithoutAResultReleasesNothing()
    {
        await ProveEndAsync();
        using var bridge = Restart();
        bridge.Reconciliation.IsAvailable = true;

        Assert.Equal(ReleaseOutcome.NotProven, await bridge.Release.ReconcileAsync(requestedInBridgeApp: true));
        Assert.Equal(1, bridge.Reconciliation.Calls);
        Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Dispatch());
    }

    [Fact]
    public async Task AProvenEffectFreesTheSessionButNotTheOrder()
    {
        await ProveEndAsync();
        using (var bridge = Restart())
        {
            var old = bridge.Journal.ReadOpen()[0];
            bridge.Reconciliation.IsAvailable = bridge.Reconciliation.EffectProven = true;

            Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ReconcileAsync(requestedInBridgeApp: true));

            Assert.Null(bridge.Journal.FindBlock());
            Assert.Equal(0, bridge.Calls.Calls);
            Assert.Equal(ErrorCode.NotDispatched, bridge.Dispatch(bridge.NewEntry() with { Generation = 2 }));
            Assert.Equal(ErrorCode.ResultNotAvailable, bridge.Dispatch(bridge.NewEntry() with { OperationId = old.OperationId }));
        }

        using var next = Restart();
        Assert.Equal(3, next.Journal.Generation);
        Assert.Equal(ErrorCode.OutcomeUnknown, next.Journal.ReadLast()!.Error);
        Assert.Equal(ReleaseOutcome.NotAllowed, await next.Release.ReconcileAsync(requestedInBridgeApp: true));
        Assert.Null(next.Dispatch());
    }

    /// <summary>All calls returned, the report says "ended", but the effect is open. That is no way into the comparison.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AnOrderlyReturnIsNoWayAroundTheProof(int processes)
    {
        using var other = await TempFolders.SetUpAsync();
        using (var bridge = new BridgeRun(other.Folders))
        {
            bridge.EndOldProcesses();
            bridge.Activations.ActivationsEnded = false;
            bridge.Reconciliation.IsAvailable = bridge.Reconciliation.EffectProven = true;
            Assert.Null(bridge.Dispatch());
            for (int i = 0; i < processes; i++)
                Assert.Null(bridge.Identify(BridgeRun.WaveLab with { Id = 7 + i }));
            Assert.Null(bridge.Check(effect: false, ErrorCode.OutcomeUnknown));

            Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Close(effect: false, ErrorCode.OutcomeUnknown));
            Assert.Equal(ReleaseOutcome.NotAllowed, await bridge.Release.ReconcileAsync(requestedInBridgeApp: true));
            Assert.Equal((0, 1), (bridge.Reconciliation.Calls, bridge.Calls.Calls));
        }

        using var next = new BridgeRun(other.Folders);
        next.Platform.AbsentProcesses.UnionWith([7, 8, BridgeRun.Bridge.Id]);
        next.Activations.ActivationsEnded = false;
        Assert.Equal(ReleaseOutcome.NotProven, await next.Release.ProveExecutionEndedAsync());
        await next.AssertNothingRunsAsync(ErrorCode.PredecessorUnresolved);
    }

    [Fact]
    public async Task AFreeSessionHasNothingToProve()
    {
        using var other = await TempFolders.SetUpAsync();
        using var bridge = new BridgeRun(other.Folders);

        Assert.Equal(ReleaseOutcome.NotAllowed, await bridge.Release.ProveExecutionEndedAsync());
    }

    /// <summary>The journal decides at the moment of writing, not when the examination began.</summary>
    [Fact]
    public async Task OwnershipLostDuringTheExaminationStoresNothing()
    {
        using var bridge = Restart();
        bridge.Activations.Asking = bridge.Ownership.Dispose;

        Assert.Equal(ReleaseOutcome.NotAllowed, await bridge.Release.ProveExecutionEndedAsync());
        Assert.Equal(new OrderEvidence(false, false), Assert.Single(bridge.Journal.ReadOpen()).Evidence);
    }

    [Fact]
    public async Task OfTwoReleasesOnlyOneIsStored()
    {
        await ProveEndAsync();
        using var bridge = Restart();
        var open = bridge.Journal.ReadOpen()[0];

        Assert.Null(bridge.Journal.RecordEffect(Guid.NewGuid()));
        Assert.NotNull(bridge.Journal.RecordEffect(open.RequestId));
        Assert.Null(bridge.Journal.RecordEffect(open.RequestId));
        Assert.Null(bridge.Journal.RecordProof(open.RequestId));
        Assert.Equal(3, bridge.Journal.Generation);
    }

    /// <summary>The comparison belongs to the journal, so a second release object is no way around the first one.</summary>
    [Fact]
    public async Task NoSecondComparisonAndNoNormalWorkWhileOneRuns()
    {
        await ProveEndAsync();
        using var bridge = Restart();
        var paused = new PausedReconciliation();
        var first = ReleaseWith(bridge, paused).ReconcileAsync(requestedInBridgeApp: true);

        Assert.Equal(ReleaseOutcome.NotAllowed, await ReleaseWith(bridge, paused).ReconcileAsync(requestedInBridgeApp: true));
        Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Dispatch());
        Assert.Equal((false, 1, 0, 0), (first.IsCompleted, paused.Calls, bridge.Dispatches, bridge.Calls.Calls));

        paused.First.SetResult(true);
        Assert.Equal(ReleaseOutcome.Stored, await first);
        Assert.Equal(ReleaseOutcome.NotAllowed, await ReleaseWith(bridge, paused).ReconcileAsync(requestedInBridgeApp: true));
        Assert.Equal(1, paused.Calls);
        Assert.Null(bridge.Dispatch());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AComparisonThatProvedNothingCanBeRequestedAgain(bool fails)
    {
        await ProveEndAsync();
        using var bridge = Restart();
        var paused = new PausedReconciliation();
        var release = ReleaseWith(bridge, paused);
        var first = release.ReconcileAsync(requestedInBridgeApp: true);

        if (fails)
        {
            paused.First.SetException(new IOException());
            await Assert.ThrowsAsync<IOException>(() => first);
        }
        else
        {
            paused.First.SetResult(false);
            Assert.Equal(ReleaseOutcome.NotProven, await first);
        }

        Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Dispatch());
        Assert.Equal(ReleaseOutcome.Stored, await release.ReconcileAsync(requestedInBridgeApp: true));
        Assert.Equal(2, paused.Calls);
    }

    private static SessionRelease ReleaseWith(BridgeRun bridge, IReconciliation reconciliation) =>
        new(bridge.Journal, new CompletionCheck(bridge.Journal, bridge.Platform, bridge.Activations, bridge.CountWaveLabAsync), reconciliation);

    /// <summary>The first call waits for its answer. Every later one proves the effect at once.</summary>
    private sealed class PausedReconciliation : IReconciliation
    {
        public TaskCompletionSource<bool> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }
        public bool IsAvailable => true;

        public Task<bool> ProveEffectAsync(JournalEntry entry) => ++Calls == 1 ? First.Task : Task.FromResult(true);
    }

    /// <summary>The old generation is offered without a pause while the session becomes free.</summary>
    [Fact]
    public async Task NoOrderSlipsPastTheNewGeneration()
    {
        await ProveEndAsync();
        using var bridge = Restart();
        bridge.Reconciliation.IsAvailable = bridge.Reconciliation.EffectProven = true;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var offers = Task.Run(() =>
        {
            ErrorCode? answer;
            do
            {
                answer = bridge.Dispatch(bridge.NewEntry() with { Generation = 2 });
                started.TrySetResult();
            }
            while (answer == ErrorCode.PredecessorUnresolved);
            return answer;
        });
        await started.Task;

        Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ReconcileAsync(requestedInBridgeApp: true));

        Assert.Equal(ErrorCode.NotDispatched, await offers.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal((0, 0), (bridge.Dispatches, bridge.Calls.Calls));
        Assert.Null(bridge.Dispatch());
    }
}
