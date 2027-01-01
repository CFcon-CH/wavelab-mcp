using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Dispatch;

[Collection(SerialDispatchCollection.Name)]
public sealed class OrderQueueTests
{
    [Theory]
    [InlineData(ErrorCode.JournalMissing, ErrorCode.ProfileMismatch, ErrorCode.StartForbidden, ErrorCode.JournalMissing)]
    [InlineData(null, ErrorCode.ProfileMismatch, ErrorCode.StartForbidden, ErrorCode.ProfileMismatch)]
    [InlineData(null, null, ErrorCode.StartForbidden, ErrorCode.StartForbidden)]
    [InlineData(null, null, null, null)]
    public async Task CachedReadyRequiresPreflightButNeverStartsAgain(ErrorCode? journal, ErrorCode? capability, ErrorCode? permission,
        ErrorCode? expected)
    {
        var fixture = new DispatchFixture { CapabilityBlock = capability, Permission = permission };
        var queue = fixture.Create();
        fixture.Block = journal;
        var request = NewRequest("connect");

        var answer = await queue.SubmitAsync(request, Guid.NewGuid());

        if (expected is { } code)
            Assert.Equal(new OrderFailed(request.CorrelationId, code), answer);
        else
            Assert.Equal("ready", Assert.IsType<OrderCompleted>(answer).Data.GetProperty("state").GetString());
        Assert.Equal(journal is null ? BlockScope.None : BlockScope.Session, queue.Read().Block);
        Assert.Empty(fixture.Started);
        Assert.Equal(0, fixture.Intents);
    }

    [Fact]
    public async Task StartForbiddenAlsoRefusesCachedReadyWhileAnOrderRuns()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var connection = Guid.NewGuid();
        var running = queue.SubmitAsync(NewRequest(), connection);
        try
        {
            await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Block = ErrorCode.PredecessorUnresolved;
            fixture.Permission = ErrorCode.StartForbidden;
            var request = NewRequest("connect");

            Assert.Equal(new OrderFailed(request.CorrelationId, ErrorCode.StartForbidden), await queue.SubmitAsync(request, connection));
            Assert.Equal(BlockScope.None, queue.Read().Block);
            Assert.Single(fixture.Started);
            Assert.Equal(1, fixture.Intents);
        }
        finally
        {
            fixture.Release.TrySetResult();
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task DoesNotHandOffAWaitingOrderAfterItsConnectionEnds()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var disconnected = Guid.NewGuid();
        var first = queue.SubmitAsync(NewRequest(), Guid.NewGuid());
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waitingRequest = NewRequest();
        var waiting = queue.SubmitAsync(waitingRequest, disconnected);
        Assert.Equal(1, queue.Depth);

        queue.Abandon(disconnected);

        Assert.Equal(new OrderFailed(waitingRequest.CorrelationId, ErrorCode.NotDispatched), await waiting);
        Assert.Equal(0, queue.Depth);
        fixture.Release.TrySetResult();
        Assert.IsType<OrderCompleted>(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(fixture.Started);
        await queue.CloseAsync();
    }

    [Fact]
    public async Task FourWaitingOrdersAreHandedOffInAdmissionOrderAcrossConnections()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var connection = Guid.NewGuid();
        var requests = Enumerable.Range(0, 5).Select(_ => NewRequest()).ToArray();
        var first = queue.SubmitAsync(requests[0], connection);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiting = requests.Skip(1).Select(request => queue.SubmitAsync(request, Guid.NewGuid())).ToArray();
        var overflow = NewRequest();

        Assert.Equal(4, queue.Depth);
        Assert.Equal(new OrderFailed(overflow.CorrelationId, ErrorCode.QueueFull), await queue.SubmitAsync(overflow, connection));
        Assert.Single(fixture.Started);
        fixture.Release.TrySetResult();
        Assert.All(await Task.WhenAll(waiting.Prepend(first)).WaitAsync(TimeSpan.FromSeconds(5)), answer => Assert.IsType<OrderCompleted>(answer));
        Assert.Equal(requests.Select(request => request.OperationId), fixture.Started.Select(order => order.OperationId));
    }

    [Theory]
    [InlineData(19_999, false)]
    [InlineData(20_000, true)]
    [InlineData(20_001, true)]
    public async Task QueueDeadlineIsInclusive(int elapsed, bool expired)
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var first = queue.SubmitAsync(NewRequest(), peer);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var request = NewRequest();
        var answer = queue.SubmitAsync(request, peer);

        fixture.Clock.Advance(TimeSpan.FromMilliseconds(elapsed));
        Assert.Equal(expired ? 0 : 1, queue.Depth);
        fixture.Release.TrySetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        if (expired)
            Assert.Equal(new OrderFailed(request.CorrelationId, ErrorCode.ExpiredBeforeDispatch), await answer.WaitAsync(TimeSpan.FromSeconds(5)));
        else
            Assert.IsType<OrderCompleted>(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(expired ? 1 : 2, fixture.Started.Count);
    }

    [Fact]
    public async Task ClosingRejectsWaitersAndDoesNotForceTheRunningCallToEnd()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var active = queue.SubmitAsync(NewRequest(), peer);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiter = NewRequest();
        var pending = queue.SubmitAsync(waiter, peer);
        await queue.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(active.IsCompleted);
        Assert.Equal(new OrderFailed(waiter.CorrelationId, ErrorCode.NotDispatched), await pending);
        var late = NewRequest();
        Assert.Equal(new OrderFailed(late.CorrelationId, ErrorCode.NotDispatched), await queue.SubmitAsync(late, peer));
        fixture.Release.TrySetResult();
        Assert.IsType<OrderCompleted>(await active.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task HandoffChecksDeadlineEvenIfTimerHasNotRun()
    {
        var fixture = new DispatchFixture();
        var clock = new DeferredTimerClock(fixture.Clock);
        var queue = fixture.Create(clock: clock);
        var peer = Guid.NewGuid();
        var first = queue.SubmitAsync(NewRequest(), peer);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var request = NewRequest();
        var pending = queue.SubmitAsync(request, peer);
        fixture.Clock.Advance(TimeSpan.FromSeconds(20));
        Assert.False(pending.IsCompleted);
        fixture.Release.SetResult();
        Assert.IsType<OrderCompleted>(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(new OrderFailed(request.CorrelationId, ErrorCode.ExpiredBeforeDispatch), await pending.WaitAsync(TimeSpan.FromSeconds(5)));
        clock.Fire();
        Assert.Single(fixture.Started);
    }

    private sealed class DeferredTimerClock(ManualClock clock) : TimeProvider
    {
        private Action? fire;
        public override long TimestampFrequency => clock.TimestampFrequency;
        public override long GetTimestamp() => clock.GetTimestamp();
        public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            fire = () => callback(state);
            return clock.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
        }
        public void Fire() => fire!();
    }

    internal static OrderRequest NewRequest(string capability = "read") =>
        new(Guid.NewGuid(), Guid.NewGuid(), capability, JsonSerializer.SerializeToElement(new { }));
}
