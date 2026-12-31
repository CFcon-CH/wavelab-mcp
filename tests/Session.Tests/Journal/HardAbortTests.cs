using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Journal;

/// <summary>A real process ends without any clean-up at every boundary. The next bridge decides from the files alone.</summary>
public sealed class HardAbortTests : IAsyncLifetime
{
    private const string Finding = "p-00000000000000000004.json";
    private const string Outcome = "p-00000000000000000005.json";
    private const string Effect = "p-00000000000000000006.json";
    private TempFolders temp = null!;

    public async Task InitializeAsync() => temp = await TempFolders.SetUpAsync();

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    private async Task AbortAsync(string role, string step)
    {
        using var child = new ChildProcess([role, temp.Root, temp.Version, step]);
        await child.WaitAsync();
        Assert.True(child.WasKilled, $"The step was not reached: {step}");
    }

    [Theory]
    [InlineData("ready", null, false, false)]
    [InlineData("written journal.jsonl", ErrorCode.PredecessorUnresolved, false, false)]
    [InlineData("synced journal.jsonl", ErrorCode.PredecessorUnresolved, false, false)]
    [InlineData("called", ErrorCode.PredecessorUnresolved, false, false)]
    [InlineData("returned", ErrorCode.PredecessorUnresolved, true, false)]
    [InlineData("open publish.tmp", ErrorCode.PredecessorUnresolved, true, false)]
    [InlineData("torn publish.tmp", ErrorCode.PredecessorUnresolved, true, false)]
    [InlineData("written publish.tmp", ErrorCode.PredecessorUnresolved, true, false)]
    [InlineData("synced publish.tmp", ErrorCode.PredecessorUnresolved, true, false)]
    [InlineData("renaming " + Finding, ErrorCode.PredecessorUnresolved, true, false)]
    [InlineData("renamed " + Finding, ErrorCode.PredecessorUnresolved, true, true)]
    [InlineData("checked", ErrorCode.PredecessorUnresolved, true, true)]
    [InlineData("renaming " + Outcome, ErrorCode.PredecessorUnresolved, true, true)]
    [InlineData("renamed " + Outcome, null, true, true)]
    [InlineData("closed", null, true, true)]
    public async Task AnOrderAbortedAtAnyBoundaryIsFoundAsItWas(string step, ErrorCode? block, bool process, bool finding)
    {
        await AbortAsync("order", step);

        using var next = new BridgeRun(temp.Folders);
        var last = next.Journal.ReadLast();
        Assert.Equal(block, next.Journal.FindBlock());
        Assert.Equal(process, last?.Process is not null);
        Assert.Equal(finding, next.Journal.ReadFinding() is not null);
        if (block is not null)
        {
            Assert.Equal((default(OrderEvidence), ErrorCode.OutcomeUnknown), (last!.Evidence, last.Error));
            await next.AssertNothingRunsAsync(ErrorCode.PredecessorUnresolved);
        }
        else if (last is not null)
        {
            Assert.Equal((new OrderEvidence(true, true), null), (last.Evidence, last.Error));
        }
    }

    [Fact]
    public async Task AnAbortWhileWritingTheIntentBlocksForGood()
    {
        await AbortAsync("order", ChildRoles.TornPrefix + "journal.jsonl");

        using var next = new BridgeRun(temp.Folders);
        await next.AssertNothingRunsAsync(ErrorCode.JournalUnreadable);
    }

    [Theory]
    [InlineData("renaming " + Outcome, 1, false)]
    [InlineData("renamed " + Outcome, 2, true)]
    [InlineData("renaming " + Effect, 2, true)]
    public async Task AnAbortedReleaseKeepsTheSessionBlocked(string step, int generation, bool ended)
    {
        using (var bridge = new BridgeRun(temp.Folders))
            bridge.LeaveUnclear();

        await AbortAsync("release", step);

        using var next = new BridgeRun(temp.Folders);
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Journal.FindBlock());
        Assert.Equal(generation, next.Journal.Generation);
        Assert.Equal(new OrderEvidence(ended, false), Assert.Single(next.Journal.ReadOpen()).Evidence);
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Dispatch());
    }

    [Fact]
    public async Task AStoredReleaseIsValidAfterAnAbort()
    {
        using (var bridge = new BridgeRun(temp.Folders))
            bridge.LeaveUnclear();

        await AbortAsync("release", "renamed " + Effect);

        using var next = new BridgeRun(temp.Folders);
        Assert.Null(next.Journal.FindBlock());
        Assert.Equal(3, next.Journal.Generation);
        Assert.Equal(ErrorCode.OutcomeUnknown, next.Journal.ReadLast()!.Error);
    }

    /// <summary>Kills between and inside the system calls, where no hook reaches. Old or new state, never a third one.</summary>
    [Fact]
    public async Task AtARandomMomentTheOldOrTheNewStateIsComplete()
    {
        for (int round = 0; round < 12; round++)
        {
            using var folders = await TempFolders.SetUpAsync();
            using var child = new ChildProcess(["orders", folders.Root, folders.Version]);
            Assert.Equal(ChildRoles.Held, await child.ReadLineAsync());
            await Task.Delay(20 + (round * 7));
            await child.KillAsync();

            using var next = new BridgeRun(folders.Folders);
            Assert.Contains(next.Journal.FindBlock(), new ErrorCode?[] { null, ErrorCode.PredecessorUnresolved });
        }
    }
}
