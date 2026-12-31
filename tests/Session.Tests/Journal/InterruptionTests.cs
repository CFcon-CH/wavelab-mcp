using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Journal;

/// <summary>Failures the bridge survives. What it reports must agree with what the journal says after a restart.</summary>
public sealed class InterruptionTests : IAsyncLifetime
{
    private TempFolders temp = null!;

    public async Task InitializeAsync() => temp = await TempFolders.SetUpAsync();

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    public enum Fault
    {
        BeforeRename,
        NotRenamed,
        RenamedWithError,
        UnclearAndPresent,
        UnclearAndMissing,
        UnclearAndDamaged,
    }

    /// <summary>Lets the publication with this number fail in the given way.</summary>
    private static void Break(FaultyPlatform platform, int number, Fault fault)
    {
        string name = SessionFolders.PublicationName(number);
        if (fault == Fault.BeforeRename)
        {
            platform.Step = step =>
            {
                if (step == "written publish.tmp")
                    throw new IOException("full");
            };
            return;
        }
        platform.Renaming = (source, target) =>
        {
            if (Path.GetFileName(target) != name)
                return FaultyPlatform.Real.Rename(source, target);
            if (fault is Fault.RenamedWithError or Fault.UnclearAndPresent or Fault.UnclearAndDamaged)
                Assert.Equal(RenameOutcome.Done, FaultyPlatform.Real.Rename(source, target));
            if (fault == Fault.UnclearAndDamaged)
                File.AppendAllText(target, "x");
            if (fault is Fault.UnclearAndPresent or Fault.UnclearAndMissing)
                platform.Absence = _ => false;
            return RenameOutcome.Failed;
        };
    }

    [Theory]
    [InlineData(Fault.RenamedWithError, null, null)]
    [InlineData(Fault.BeforeRename, ErrorCode.OutcomeUnknown, ErrorCode.PredecessorUnresolved)]
    [InlineData(Fault.NotRenamed, ErrorCode.OutcomeUnknown, ErrorCode.PredecessorUnresolved)]
    [InlineData(Fault.UnclearAndPresent, ErrorCode.JournalUnwritable, null)]
    [InlineData(Fault.UnclearAndMissing, ErrorCode.JournalUnwritable, ErrorCode.PredecessorUnresolved)]
    [InlineData(Fault.UnclearAndDamaged, ErrorCode.JournalUnwritable, ErrorCode.JournalUnreadable)]
    public void AFailedFinalOutcomeNeverContradictsTheJournal(Fault fault, ErrorCode? reported, ErrorCode? afterRestart)
    {
        using (var bridge = new BridgeRun(temp.Folders))
        {
            bridge.LeaveUnclear();
            Break(bridge.Platform, 5, fault);

            Assert.Equal(reported, bridge.Close());
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Journal.FindBlock());
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Dispatch());
            Assert.Equal(1, bridge.Calls.Calls);
        }

        using var next = new BridgeRun(temp.Folders);
        Assert.Equal(afterRestart, next.Journal.FindBlock());
        if (fault != Fault.UnclearAndDamaged)
            Assert.Equal(afterRestart is null ? null : ErrorCode.OutcomeUnknown, next.Journal.ReadLast()!.Error);
    }

    [Theory]
    [InlineData(Fault.RenamedWithError, true)]
    [InlineData(Fault.NotRenamed, false)]
    public void AfterAFailedFindingNoSuccessFollows(Fault fault, bool readable)
    {
        using (var bridge = new BridgeRun(temp.Folders))
        {
            Assert.Null(bridge.Dispatch());
            Assert.Null(bridge.Identify());
            Break(bridge.Platform, 4, fault);

            Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Check());
            Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Close());
        }

        using var next = new BridgeRun(temp.Folders);
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Journal.FindBlock());
        Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(next.Journal.ReadOpen()).Error);
        Assert.Equal(readable, next.Journal.ReadFinding() is not null);
    }

    [Theory]
    [InlineData(Fault.RenamedWithError, true)]
    [InlineData(Fault.NotRenamed, false)]
    public async Task AProofThatIsNotStoredSafelySaysSo(Fault fault, bool stored)
    {
        using (var bridge = new BridgeRun(temp.Folders))
            bridge.LeaveUnclear();
        using (var bridge = new BridgeRun(temp.Folders))
        {
            bridge.EndOldProcesses();
            Break(bridge.Platform, 5, fault);

            Assert.Equal(ReleaseOutcome.ProvenNotStored, await bridge.Release.ProveExecutionEndedAsync());
            await bridge.AssertNothingRunsAsync(ErrorCode.JournalUnwritable);
        }

        using var next = new BridgeRun(temp.Folders);
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Journal.FindBlock());
        Assert.Equal(new OrderEvidence(stored, false), Assert.Single(next.Journal.ReadOpen()).Evidence);
    }

    [Theory]
    [InlineData(Fault.RenamedWithError, null)]
    [InlineData(Fault.NotRenamed, ErrorCode.PredecessorUnresolved)]
    public async Task AReleaseThatIsNotStoredSafelySaysSo(Fault fault, ErrorCode? afterRestart)
    {
        using (var bridge = new BridgeRun(temp.Folders))
            bridge.LeaveUnclear();
        using (var bridge = new BridgeRun(temp.Folders))
        {
            bridge.EndOldProcesses();
            bridge.Reconciliation.IsAvailable = bridge.Reconciliation.EffectProven = true;
            Assert.Equal(ReleaseOutcome.Stored, await bridge.Release.ProveExecutionEndedAsync());
            Break(bridge.Platform, 6, fault);

            Assert.Equal(ReleaseOutcome.ProvenNotStored, await bridge.Release.ReconcileAsync(requestedInBridgeApp: true));
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Journal.FindBlock());
        }

        using var next = new BridgeRun(temp.Folders);
        Assert.Equal(afterRestart, next.Journal.FindBlock());
        Assert.Equal(ErrorCode.OutcomeUnknown, next.Journal.ReadLast()!.Error);
    }

    [Fact]
    public void WithoutASyncedIntentThereIsNoCall()
    {
        using (var bridge = new BridgeRun(temp.Folders, new FaultyPlatform { Step = FailSync }))
        {
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Dispatch());
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Dispatch());
            Assert.Equal(0, bridge.Calls.Calls);
        }

        using var next = new BridgeRun(temp.Folders);
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Journal.FindBlock());
    }

    [Fact]
    public void AfterAFailedProcessEntryNothingFurtherIsWritten()
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());
        bridge.Platform.Step = FailSync;

        Assert.Equal(ErrorCode.JournalUnwritable, bridge.Identify());
        bridge.Platform.Step = _ => { };
        Assert.Equal(ErrorCode.JournalUnwritable, bridge.Identify());
        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Check());
    }

    [Fact]
    public void AFullDriveInTheMiddleOfAnIntentBlocksForGood()
    {
        var platform = new FaultyPlatform
        {
            Opening = (path, mode) => new TornStream(path, mode, () => throw new IOException("full")),
        };
        using (var bridge = new BridgeRun(temp.Folders, platform))
        {
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Dispatch());
            Assert.Equal(0, bridge.Calls.Calls);
        }

        using var next = new BridgeRun(temp.Folders);
        Assert.Equal(ErrorCode.JournalUnreadable, next.Journal.FindBlock());
    }

    [Fact]
    public void WithoutFreeSpaceNothingIsWritten()
    {
        var before = temp.Snapshot();
        using (var bridge = new BridgeRun(temp.Folders))
        {
            bridge.Platform.Space = _ => (1024 * 1024) - 1;
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Dispatch());
            bridge.Platform.Space = _ => throw new IOException();
            Assert.Equal(ErrorCode.JournalUnwritable, bridge.Dispatch());
        }
        Assert.Equal(before, temp.Snapshot());

        using var next = new BridgeRun(temp.Folders);
        next.Platform.Space = _ => 1024 * 1024;
        Assert.Null(next.Dispatch());
    }

    private static void FailSync(string step)
    {
        if (step == "written journal.jsonl")
            throw new IOException("sync");
    }
}
