using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

/// <summary>Handoffs and comparisons are counted separately. All evidence comes from test doubles.</summary>
public sealed class BlockCheckTests : IDisposable
{
    private readonly HostFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Fact]
    public async Task WithoutS9TheProvenEndLeavesTheBlockAlsoInTheNewGeneration()
    {
        var host = await StartWithProvenEndAsync();

        Assert.Equal(BlockCheck.ComparisonNotAvailable, await host.CheckBlockAsync());

        var shown = host.Read();
        Assert.Equal((2, BlockScope.Session, ErrorCode.PredecessorUnresolved), (shown.Status.Generation, shown.Status.Block, shown.BlockReason));
        Assert.Equal(ErrorCode.PredecessorUnresolved, HostFixture.CodeOf(await fixture.OrderAsync(Guid.NewGuid(), "read")));
        await host.StopAsync();
        var next = fixture.Start();
        Assert.Equal(ErrorCode.PredecessorUnresolved, HostFixture.CodeOf(await fixture.OrderAsync(Guid.NewGuid(), "read")));
        await next.StopAsync();
        Assert.Equal((0, 0), (fixture.Handoffs, fixture.Reconciliation.Calls));
    }

    [Fact]
    public async Task OneClickComparesOnceAndReleasesTheSession()
    {
        var host = await StartWithProvenEndAsync();
        (fixture.Reconciliation.IsAvailable, fixture.Reconciliation.EffectProven) = (true, true);

        Assert.Equal(BlockCheck.Released, await host.CheckBlockAsync());

        var shown = host.Read();
        Assert.Equal((SessionState.Disconnected, BlockScope.None, 0), (shown.Status.State, shown.Status.Block, shown.Open.Count));
        Assert.Equal((0, 1), (fixture.Handoffs, fixture.Reconciliation.Calls));
        Assert.Equal(BlockCheck.NothingOpen, await host.CheckBlockAsync());
        Assert.Equal(1, fixture.Reconciliation.Calls);
        await host.StopAsync();
    }

    [Fact]
    public async Task UnprovenEffectKeepsTheBlock()
    {
        var host = await StartWithProvenEndAsync();
        fixture.Reconciliation.IsAvailable = true;

        Assert.Equal(BlockCheck.EffectNotProven, await host.CheckBlockAsync());

        Assert.Equal(BlockScope.Session, host.Read().Status.Block);
        Assert.Equal((0, 1), (fixture.Handoffs, fixture.Reconciliation.Calls));
        await host.StopAsync();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task WithoutAProvenEndNothingIsCompared(bool processesAbsent, bool activationsEnded)
    {
        var host = await StartWithProvenEndAsync();
        (fixture.ProcessesAbsent, fixture.ActivationsEnded) = (processesAbsent, activationsEnded);
        (fixture.Reconciliation.IsAvailable, fixture.Reconciliation.EffectProven) = (true, true);

        Assert.Equal(BlockCheck.EndNotProven, await host.CheckBlockAsync());

        Assert.Equal((0, 0), (fixture.Handoffs, fixture.Reconciliation.Calls));
        await host.StopAsync();
    }

    [Fact]
    public async Task DamagedJournalIsNotCompared()
    {
        await fixture.LeaveOpenOrderAsync();
        await File.AppendAllTextAsync(Path.Combine(fixture.Folders.Journal, "journal.jsonl"), "damage");
        fixture.Reconciliation.IsAvailable = true;
        var host = fixture.Start();

        Assert.Equal(BlockCheck.NothingOpen, await host.CheckBlockAsync());

        Assert.Equal(ErrorCode.JournalUnreadable, host.Read().BlockReason);
        Assert.Equal((0, 0), (fixture.Handoffs, fixture.Reconciliation.Calls));
        await host.StopAsync();
    }

    [Fact]
    public async Task LostOwnershipIsNotCompared()
    {
        await fixture.LeaveOpenOrderAsync();
        (fixture.ProcessesAbsent, fixture.ActivationsEnded) = (true, true);
        var ownership = new FakeSessionOwnership(new SemaphoreSlim(1));
        var host = new BridgeHost(fixture.Parts(ownership));
        Assert.Equal(BlockCheck.ComparisonNotAvailable, await host.CheckBlockAsync());
        fixture.Reconciliation.IsAvailable = true;

        ownership.Dispose();

        Assert.Equal(BlockCheck.NotPossible, await host.CheckBlockAsync());
        Assert.Equal(0, fixture.Reconciliation.Calls);
        await host.StopAsync();
    }

    [Fact]
    public async Task FailedStorageOfEitherProofIsReportedAndKeepsTheBlock()
    {
        var host = await StartWithProvenEndAsync();
        fixture.RenameFails = true;
        Assert.Equal(BlockCheck.NotStored, await host.CheckBlockAsync());
        Assert.Equal(BlockScope.Session, host.Read().Status.Block);
        await host.StopAsync();

        fixture.RenameFails = false;
        host = fixture.Start();
        Assert.Equal(BlockCheck.ComparisonNotAvailable, await host.CheckBlockAsync());
        fixture.RenameFails = true;
        (fixture.Reconciliation.IsAvailable, fixture.Reconciliation.EffectProven) = (true, true);
        Assert.Equal(BlockCheck.NotStored, await host.CheckBlockAsync());
        Assert.Equal(BlockScope.Session, host.Read().Status.Block);
        await host.StopAsync();
    }

    [Fact]
    public async Task ProductComparisonIsNeverAvailable()
    {
        var product = new NoReconciliation();

        Assert.False(product.IsAvailable);
        Assert.False(await product.ProveEffectAsync(new JournalEntry(Guid.Empty, Guid.Empty, 1, default, default, default, null)));
    }

    private async Task<BridgeHost> StartWithProvenEndAsync()
    {
        await fixture.LeaveOpenOrderAsync();
        (fixture.ProcessesAbsent, fixture.ActivationsEnded) = (true, true);
        return fixture.Start();
    }
}
