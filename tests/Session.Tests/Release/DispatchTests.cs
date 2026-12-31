using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Tests.Ownership;

namespace WaveLab.Mcp.Session.Tests.Release;

/// <summary>
/// The table of the block, one row per case: end of the execution, journal, ownership and effect. The comparison is a test
/// double, its calls are shown separately and are no comparison with WaveLab.
/// </summary>
public sealed class DispatchTests : IAsyncLifetime
{
    private TempFolders temp = null!;

    public async Task InitializeAsync() => temp = await TempFolders.SetUpAsync();

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    public enum JournalFault
    {
        None,
        Missing,
        Empty,
        Unreadable,
    }

    [Theory]
    [InlineData(true, JournalFault.None, true, false, 0, 1)]
    [InlineData(true, JournalFault.None, true, true, 1, 1)]
    [InlineData(true, JournalFault.Missing, true, false, 0, 0)]
    [InlineData(true, JournalFault.Empty, true, true, 0, 0)]
    [InlineData(true, JournalFault.Unreadable, true, true, 0, 0)]
    [InlineData(true, JournalFault.None, false, false, 0, 0)]
    [InlineData(true, JournalFault.None, false, true, 0, 0)]
    [InlineData(false, JournalFault.None, true, false, 0, 0)]
    [InlineData(false, JournalFault.None, true, true, 0, 0)]
    [InlineData(false, JournalFault.Missing, false, true, 0, 0)]
    public async Task OnlyAllProofsTogetherAllowADispatch(bool ended, JournalFault fault, bool owned, bool effect, int dispatches, int comparisons)
    {
        using (var bridge = new BridgeRun(temp.Folders))
            bridge.LeaveUnclear();
        if (ended)
        {
            using var bridge = new BridgeRun(temp.Folders);
            bridge.EndOldProcesses();
            Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ProveExecutionEndedAsync());
        }
        Damage(fault);

        using var next = new BridgeRun(temp.Folders);
        if (!owned)
            next.Ownership.Dispose();
        next.Reconciliation.IsAvailable = true;
        next.Reconciliation.EffectProven = effect;

        await next.Release.ReconcileAsync(requestedInBridgeApp: true);
        next.Dispatch();

        Assert.Equal((dispatches, comparisons, dispatches), (next.Dispatches, next.Reconciliation.Calls, next.Calls.Calls));
    }

    /// <summary>What does not count: an output file, elapsed time, a changed clock, a restart and an ended process alone.</summary>
    [Fact]
    public async Task NothingButTheProofsCounts()
    {
        using (var bridge = new BridgeRun(temp.Folders))
            bridge.LeaveUnclear();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "output.wav"), "looks right");

        for (int restart = 0; restart < 3; restart++)
        {
            using var next = new BridgeRun(temp.Folders);
            next.EndOldProcesses();
            next.Activations.ActivationsEnded = false;
            next.Clock.Advance(TimeSpan.FromDays(3650));

            Assert.Equal(ReleaseOutcome.NotProven, await next.Release.ProveExecutionEndedAsync());
            await next.AssertNothingRunsAsync(ErrorCode.PredecessorUnresolved);
        }
    }

    private void Damage(JournalFault fault)
    {
        string file = temp.Folders.JournalFile;
        switch (fault)
        {
            case JournalFault.Missing:
                File.Delete(file);
                break;
            case JournalFault.Empty:
                File.WriteAllText(file, "");
                break;
            case JournalFault.Unreadable:
                File.AppendAllText(file, "x");
                break;
        }
    }
}
