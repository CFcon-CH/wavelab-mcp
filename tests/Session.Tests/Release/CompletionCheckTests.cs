using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Tests.Ownership;

namespace WaveLab.Mcp.Session.Tests.Release;

/// <summary>Condition 3, the end of all activations, comes from a test double. Before S3 nothing can prove it.</summary>
public sealed class CompletionCheckTests : IAsyncLifetime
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

    private static Task<bool> ProveAsync(BridgeRun bridge, IActivationEvidence? activations) =>
        new CompletionCheck(bridge.Journal, bridge.Platform, activations, bridge.CountWaveLabAsync).ProveExecutionEndedAsync(bridge.Journal.ReadOpen()[0]);

    [Fact]
    public async Task AllConditionsTogetherAreAProof()
    {
        using var bridge = new BridgeRun(temp.Folders);
        bridge.EndOldProcesses();

        Assert.True(await ProveAsync(bridge, bridge.Activations));
    }

    [Fact]
    public async Task TheProductCannotProveIt()
    {
        using var bridge = new BridgeRun(temp.Folders);
        bridge.EndOldProcesses();

        Assert.False(await ProveAsync(bridge, activations: null));
    }

    [Fact]
    public async Task APendingActivationIsNoProof()
    {
        using var bridge = new BridgeRun(temp.Folders);
        bridge.EndOldProcesses();
        bridge.Activations.ActivationsEnded = false;

        Assert.False(await ProveAsync(bridge, bridge.Activations));
    }

    /// <summary>A reused number looks the same: there is a process, so nothing is proven, whatever its start time.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnyProcessUnderARecordedNumberIsNoProof(bool waveLab)
    {
        using var bridge = new BridgeRun(temp.Folders);
        bridge.Platform.AbsentProcesses.Add(waveLab ? BridgeRun.Bridge.Id : BridgeRun.WaveLab.Id);

        Assert.False(await ProveAsync(bridge, bridge.Activations));
    }

    [Fact]
    public async Task AnotherOrderIsNoProof()
    {
        using var bridge = new BridgeRun(temp.Folders);
        bridge.EndOldProcesses();
        JournalEntry other = bridge.Journal.ReadOpen()[0] with { RequestId = Guid.NewGuid() };

        Assert.False(await new CompletionCheck(bridge.Journal, bridge.Platform, bridge.Activations, bridge.CountWaveLabAsync)
            .ProveExecutionEndedAsync(other));
    }

    [Fact]
    public async Task WithoutOwnershipThereIsNoProof()
    {
        using var bridge = new BridgeRun(temp.Folders);
        bridge.EndOldProcesses();
        bridge.Ownership.Dispose();

        Assert.False(await ProveAsync(bridge, bridge.Activations));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task OnlyExactlyOneRecordedProcessCanBeProven(int processes)
    {
        using var other = await TempFolders.SetUpAsync();
        using (var bridge = new BridgeRun(other.Folders))
        {
            Assert.Null(bridge.Dispatch());
            for (int i = 0; i < processes; i++)
                Assert.Null(bridge.Identify(BridgeRun.WaveLab with { Id = 7 + i }));
        }

        using var next = new BridgeRun(other.Folders);
        next.EndOldProcesses();
        next.Platform.AbsentProcesses.UnionWith([7, 8]);
        Assert.False(await ProveAsync(next, next.Activations));
        Assert.Equal(ReleaseOutcome.NotProven, await next.Release.ProveExecutionEndedAsync());
    }
}
