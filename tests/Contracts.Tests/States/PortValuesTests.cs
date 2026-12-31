using System.Text.Json;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Contracts.Tests.States;

public sealed class PortValuesTests
{
    private static readonly Guid Request = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Operation = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Connection = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTimeOffset At = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    internal static Order Order { get; } =
        new(Request, Operation, Connection, 7, "carrier_selftest", EffectClass.HelperDocument, JsonElement.Parse("{}"));

    internal static JournalEntry Entry { get; } =
        new(Request, Operation, 7, EffectClass.HelperDocument, At, new OrderEvidence(true, false), ErrorCode.OutcomeUnknown)
        {
            Process = new ProcessIdentity(4711, At),
        };

    [Fact]
    public void AnOrderKeepsItsThreeIdentitiesApart()
    {
        Assert.Equal((Request, Operation, Connection), (Order.RequestId, Order.OperationId, Order.ConnectionId));
        Assert.Equal((7L, "carrier_selftest", EffectClass.HelperDocument), (Order.Generation, Order.Capability, Order.Effect));
        Assert.Equal(JsonValueKind.Object, Order.Arguments.ValueKind);
    }

    [Fact]
    public void AJournalEntryHoldsMetadataAndEvidence()
    {
        Assert.Equal((Request, Operation, 7L), (Entry.RequestId, Entry.OperationId, Entry.Generation));
        Assert.Equal((EffectClass.HelperDocument, At), (Entry.Effect, Entry.IntentAt));
        Assert.Equal((new OrderEvidence(true, false), ErrorCode.OutcomeUnknown), (Entry.Evidence, Entry.Error!.Value));
        Assert.Equal((4711, At), (Entry.Process!.Id, Entry.Process.StartedAt));
    }

    [Fact]
    public void AStatusNamesOnlyTheScopeOfABlock()
    {
        var status = new SessionStatus(SessionState.ReconciliationRequired, TimeSpan.FromSeconds(3), 7, 2, BlockScope.Session,
            BridgeBuildInfo.Current);

        Assert.Equal((SessionState.ReconciliationRequired, TimeSpan.FromSeconds(3), 7L), (status.State, status.Age, status.Generation));
        Assert.Equal((2, BlockScope.Session, BridgeBuildInfo.Current), (status.QueueDepth, status.Block, status.Build));
    }

    [Fact]
    public void OnlyTheSuccessValueIsASuccess()
    {
        Assert.Null(new PlatformReply(PlatformErrors.Success, true, default).Error);
        Assert.Equal(ErrorCode.OutcomeUnknown, new PlatformReply(1, true, default).Error);
    }

    [Fact]
    public void ASecondBridgeInTheSessionIsRefusedUntilTheFirstEnds()
    {
        using var slot = new SemaphoreSlim(1, 1);
        using var second = new FakeSessionOwnership(slot);
        using (var first = new FakeSessionOwnership(slot))
        {
            Assert.Null(first.Acquire());
            Assert.Null(first.Acquire());
            Assert.Equal(ErrorCode.SessionInUse, second.Acquire());
            Assert.True(first.IsHeld);
            Assert.False(second.IsHeld);
        }
        Assert.Null(second.Acquire());
    }

    [Fact]
    public async Task ThePeriodicTimerOfTheClockFiresUntilItIsDisposed()
    {
        var clock = new ManualClock();
        var fired = new List<TimeSpan>();
        long start = clock.GetTimestamp();
        ITimer timer = clock.CreateTimer(_ => fired.Add(clock.GetElapsedTime(start)), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));

        clock.Advance(TimeSpan.FromSeconds(4));
        await timer.DisposeAsync();
        clock.Advance(TimeSpan.FromSeconds(4));

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)], fired);
    }

    [Fact]
    public async Task ThePlatformDoubleCountsEveryCallAndCanRefuseDisconnectBlockAndDelay()
    {
        var clock = new ManualClock();
        var platform = new FakePlatform(clock);
        Assert.True((await platform.ActivateAsync()).Value);

        platform.Behaviour = PlatformBehaviour.Refuse;
        Assert.Equal(ErrorCode.OutcomeUnknown, (await platform.CheckReadyAsync()).Error);
        platform.RefusalEvidence = new PlatformCallEvidence(CallStage.Invocation, CallPosition.First, CallNotExecuted: true, NoEarlierEffect: true);
        Assert.Equal(ErrorCode.NotDispatched, (await platform.ExecuteAsync(Order)).Error);

        platform.Behaviour = PlatformBehaviour.Disconnect;
        Assert.Equal(ErrorCode.OutcomeUnknown, (await platform.ExecuteAsync(Order)).Error);

        platform.Behaviour = PlatformBehaviour.AnswerLate;
        platform.Delay = TimeSpan.FromSeconds(30);
        Task<PlatformReply> late = platform.ExecuteAsync(Order);
        clock.Advance(TimeSpan.FromMilliseconds(29_999));
        Assert.False(late.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Null((await late).Error);

        platform.Behaviour = PlatformBehaviour.Block;
        Task<PlatformReply> blocked = platform.ExecuteAsync(Order);
        clock.Advance(TimeSpan.FromDays(1));
        Assert.False(blocked.IsCompleted);
        platform.Release();
        Assert.Null((await blocked).Error);

        Assert.Equal((1, 1, 4, 6), (platform.Activations, platform.ReadyChecks, platform.Executions, platform.Calls));
    }
}
