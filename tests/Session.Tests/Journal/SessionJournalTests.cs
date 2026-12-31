using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Journal;

public sealed class SessionJournalTests : IAsyncLifetime
{
    private TempFolders temp = null!;

    public async Task InitializeAsync() => temp = await TempFolders.SetUpAsync();

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public void ARunningOrderBlocksTheNextOne()
    {
        using (var bridge = new BridgeRun(temp.Folders))
        {
            Assert.Empty(bridge.Journal.ReadOpen());
            Assert.Null(bridge.Journal.ReadLast());
            Assert.Null(bridge.Journal.ReadFinding());

            Assert.Null(bridge.Dispatch());
            Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Journal.FindBlock());
            Assert.Null(bridge.Identify());
            Assert.Null(bridge.Check());
            Assert.Equal(new InterimFinding(true, null), bridge.Journal.ReadFinding());
            Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Dispatch(bridge.Entry with { RequestId = Guid.NewGuid() }));
        }
    }

    [Fact]
    public void AClosedOrderIsReadAsSuccessAfterARestart()
    {
        JournalEntry order;
        using (var bridge = new BridgeRun(temp.Folders))
        {
            Assert.Null(bridge.Dispatch());
            Assert.Null(bridge.Identify());
            Assert.Null(bridge.Check());
            Assert.Null(bridge.Close());
            Assert.Null(bridge.Journal.FindBlock());
            Assert.Equal(1, bridge.Journal.Generation);
            order = bridge.Entry;
        }

        using var next = new BridgeRun(temp.Folders);
        Assert.Null(next.Journal.FindBlock());
        Assert.Equal(1, next.Journal.Generation);
        Assert.Empty(next.Journal.ReadOpen());
        Assert.Equal(order with { Evidence = new OrderEvidence(true, true), Process = BridgeRun.WaveLab }, next.Journal.ReadLast());
        Assert.Null(next.Dispatch());
    }

    [Fact]
    public void AnOpenOrderIsUnknownWhateverTheCheckFound()
    {
        JournalEntry order;
        using (var bridge = new BridgeRun(temp.Folders))
        {
            bridge.LeaveUnclear();
            order = bridge.Entry;
        }

        using var next = new BridgeRun(temp.Folders);
        var expected = order with { Error = ErrorCode.OutcomeUnknown, Process = BridgeRun.WaveLab };
        Assert.Equal(expected, Assert.Single(next.Journal.ReadOpen()));
        Assert.Equal(expected, next.Journal.ReadLast());
        Assert.Equal(new InterimFinding(true, null), next.Journal.ReadFinding());
    }

    [Fact]
    public void OnlyTheCurrentGenerationIsAccepted()
    {
        using var bridge = new BridgeRun(temp.Folders);

        Assert.Equal(ErrorCode.NotDispatched, bridge.Dispatch(bridge.Entry with { Generation = 0 }));
        Assert.Equal(ErrorCode.NotDispatched, bridge.Dispatch(bridge.Entry with { Generation = 2 }));
        Assert.Equal(0, bridge.Dispatches);
        Assert.Null(bridge.Journal.FindBlock());
    }

    [Theory]
    [InlineData(EffectClass.None)]
    [InlineData(EffectClass.Montage)]
    public void AKnownOperationIsNeverAcceptedAgain(EffectClass effect)
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());
        Assert.Null(bridge.Check());
        Assert.Null(bridge.Close());

        Assert.Equal(ErrorCode.ResultNotAvailable, bridge.Dispatch(bridge.NewEntry(effect) with { OperationId = bridge.Entry.OperationId }));
        Assert.Equal((1, 1), (bridge.Dispatches, bridge.Calls.Calls));
        Assert.Null(bridge.Journal.FindBlock());
    }

    [Fact]
    public void AnUnknownEffectClassIsRefusedEvenWithAProof()
    {
        using var bridge = new BridgeRun(temp.Folders);

        Assert.Equal(ErrorCode.InstallationUnproven, bridge.Dispatch(bridge.NewEntry((EffectClass)99)));
        Assert.Null(bridge.Dispatch(bridge.NewEntry(EffectClass.File)));
    }

    [Fact]
    public void ProcessesAreRecordedForTheOwnOpenOrderOnly()
    {
        using (var bridge = new BridgeRun(temp.Folders))
        {
            Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Identify());
            Assert.Null(bridge.Dispatch());
            Assert.Null(bridge.Identify());
            Assert.Null(bridge.Identify());
            Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Journal.RecordProcess(Guid.NewGuid(), BridgeRun.WaveLab));
            Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Identify(BridgeRun.WaveLab with { Id = 0 }));
            Assert.Null(bridge.Identify(BridgeRun.WaveLab with { Id = 5 }));
            Assert.Equal(BridgeRun.WaveLab, Assert.Single(bridge.Journal.ReadOpen()).Process);
        }

        // A restarted bridge must not guess the process of an order it did not run.
        using var next = new BridgeRun(temp.Folders);
        var open = Assert.Single(next.Journal.ReadOpen());
        Assert.Equal(ErrorCode.OutcomeUnknown, next.Journal.RecordProcess(open.RequestId, BridgeRun.WaveLab with { Id = 6 }));
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Journal.FindBlock());
    }

    [Fact]
    public void ARestartedBridgeCannotCloseAnOldOrder()
    {
        JournalEntry order;
        using (var bridge = new BridgeRun(temp.Folders))
        {
            bridge.LeaveUnclear();
            order = bridge.Entry;
        }

        using var next = new BridgeRun(temp.Folders);
        var files = temp.Folders.Published;
        int before = Directory.GetFiles(files).Length;

        Assert.Equal(ErrorCode.OutcomeUnknown, next.Journal.Publish(order with { Evidence = new OrderEvidence(true, true) }));
        Assert.Equal(before, Directory.GetFiles(files).Length);
        Assert.Equal(ErrorCode.PredecessorUnresolved, next.Journal.FindBlock());
    }

    [Fact]
    public void AReportedUnknownOutcomeIsNeverFollowedByASuccess()
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());
        Assert.Null(bridge.Check());

        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Close(effect: false, ErrorCode.OutcomeUnknown));
        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Close());
        Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Journal.FindBlock());
    }

    [Fact]
    public void AfterARefusedReportNoFindingAndNoOutcomeFollow()
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());

        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Check(effect: false));
        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Check());
        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Close());
        Assert.Null(bridge.Journal.ReadFinding());

        // Its process may still become known. That is needed for a later proof.
        Assert.Null(bridge.Identify());
    }

    [Fact]
    public void AnOutcomeCannotBeBetterThanTheFinding()
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());
        Assert.Null(bridge.Check(effect: false, ErrorCode.VerificationFailed));

        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Close());
        Assert.Equal(new InterimFinding(false, ErrorCode.VerificationFailed), bridge.Journal.ReadFinding());
        Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(bridge.Journal.ReadOpen()).Error);
    }

    [Fact]
    public void AKnownEffectWithAnErrorCanBeClosed()
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());
        Assert.Null(bridge.Check(effect: true, ErrorCode.PayloadTooLarge));

        Assert.Null(bridge.Close(effect: true, ErrorCode.PayloadTooLarge));
        Assert.Null(bridge.Journal.FindBlock());
        Assert.Equal(ErrorCode.PayloadTooLarge, bridge.Journal.ReadLast()!.Error);
    }

    [Fact]
    public void LostOwnershipBlocksEveryWrite()
    {
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());
        Assert.Null(bridge.Check());

        bridge.Ownership.Dispose();

        Assert.Equal(new SessionProof(JournalValid: true, OwnershipValid: false), bridge.Journal.Proof);
        Assert.Equal(ErrorCode.SessionInUse, bridge.Journal.FindBlock());
        Assert.Equal(ErrorCode.SessionInUse, bridge.Identify());
        Assert.Equal(ErrorCode.OutcomeUnknown, bridge.Close());
    }

    [Fact]
    public void ASecondBridgeOnTheSameJournalIsBlocked()
    {
        using var bridge = new BridgeRun(temp.Folders);

        // Another login session: own ownership, the same files.
        using var slot = new SemaphoreSlim(1);
        using var ownership = new TestDoubles.Fakes.FakeSessionOwnership(slot);
        Assert.Null(ownership.Acquire());
        using var second = new SessionJournal(ownership, temp.Folders, new FaultyPlatform(), TimeProvider.System, BridgeRun.Bridge);

        Assert.Equal(ErrorCode.JournalUnwritable, second.FindBlock());
        Assert.Null(bridge.Dispatch());
    }

    [Fact]
    public void AnEndedJournalAcceptsNothing()
    {
        using var bridge = new BridgeRun(temp.Folders);
        bridge.Journal.Dispose();

        Assert.Equal(ErrorCode.JournalUnwritable, bridge.Journal.FindBlock());
        Assert.Equal(ErrorCode.JournalUnwritable, bridge.Dispatch());
    }
}
