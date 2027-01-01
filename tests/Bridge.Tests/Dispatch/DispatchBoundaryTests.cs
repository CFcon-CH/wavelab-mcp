using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;
using static WaveLab.Mcp.Bridge.Tests.Dispatch.OrderQueueTests;

namespace WaveLab.Mcp.Bridge.Tests.Dispatch;

[Collection(SerialDispatchCollection.Name)]
public sealed class DispatchBoundaryTests
{
    [Fact]
    public async Task ConnectAcknowledgesWithoutWaitingForActivationOrTakingAPlace()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create(SessionState.Disconnected);
        var read = NewRequest();
        var peer = Guid.NewGuid();
        Assert.Equal(new OrderFailed(read.CorrelationId, ErrorCode.NotReady), await queue.SubmitAsync(read, peer));
        var first = NewRequest("connect");
        var reply = Assert.IsType<OrderCompleted>(await queue.SubmitAsync(first, peer).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("connecting", reply.Data.GetProperty("state").GetString());
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, queue.Depth);
        Assert.Empty(fixture.Published);
        Assert.Equal(1, fixture.Writes);
        var second = NewRequest("connect");
        Assert.Equal(new OrderFailed(second.CorrelationId, ErrorCode.NotReady), await queue.SubmitAsync(second, Guid.NewGuid()));
        var duplicate = first with { CorrelationId = Guid.NewGuid() };
        var receipt = Assert.IsType<OrderCompleted>(await queue.SubmitAsync(duplicate, peer));
        Assert.Equal(duplicate.CorrelationId, receipt.CorrelationId);
        Assert.Equal("connecting", receipt.Data.GetProperty("state").GetString());
        Assert.Single(fixture.Started);
        fixture.Release.SetResult();
    }

    [Fact]
    public async Task ConnectWithoutAFreeStateDoesNotActivateAndASafeFailureSettles()
    {
        var fixture = new DispatchFixture { Execution = order => Task.FromResult<OrderAnswer>(new OrderFailed(order.RequestId, ErrorCode.ClassNotRegistered)) };
        var queue = fixture.Create(SessionState.Recovering);
        var peer = Guid.NewGuid();
        var refused = NewRequest("connect");
        Assert.Equal(new OrderFailed(refused.CorrelationId, ErrorCode.NotReady), await queue.SubmitAsync(refused, peer));
        Assert.Empty(fixture.Started);

        queue.Observe(SessionState.Disconnected, fixture.Generation);
        var allowed = NewRequest("connect");
        Assert.IsType<OrderCompleted>(await queue.SubmitAsync(allowed, peer));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (queue.Read().State != SessionState.Disconnected)
            await Task.Delay(1, timeout.Token);
        Assert.Equal(new OrderFailed(allowed.CorrelationId, ErrorCode.ClassNotRegistered), await queue.SubmitAsync(allowed, peer));
        Assert.Single(fixture.Started);
        Assert.Contains(fixture.Published, entry => entry.Evidence.ExecutionEnded && entry.Error == ErrorCode.ClassNotRegistered);
    }

    [Fact]
    public async Task ConnectInReadyReturnsReadyWithoutPreparingAnActivation()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var connect = NewRequest("connect");
        var reply = Assert.IsType<OrderCompleted>(await queue.SubmitAsync(connect, peer).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("ready", reply.Data.GetProperty("state").GetString());
        Assert.Equal(SessionState.Ready, queue.Read().State);
        Assert.Equal(0, queue.Depth);
        Assert.Equal(0, fixture.Intents);
        Assert.Empty(fixture.Started);
        var replay = connect with { CorrelationId = Guid.NewGuid() };
        Assert.Equal(replay.CorrelationId, Assert.IsType<OrderCompleted>(await queue.SubmitAsync(replay, peer)).CorrelationId);
        Assert.Equal(new OrderFailed(replay.CorrelationId, ErrorCode.ResultNotAvailable), await queue.SubmitAsync(replay, Guid.NewGuid()));
    }

    [Fact]
    public async Task ConnectInReadyReturnsTheJournalBlockWithoutPreparingAnActivation()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        fixture.Block = ErrorCode.PredecessorUnresolved;
        var connect = NewRequest("connect");

        Assert.Equal(new OrderFailed(connect.CorrelationId, ErrorCode.PredecessorUnresolved), await queue.SubmitAsync(connect, Guid.NewGuid()));
        Assert.Equal(BlockScope.Session, queue.Read().Block);
        Assert.Equal(0, queue.Depth);
        Assert.Equal(0, fixture.Intents);
        Assert.Empty(fixture.Started);
    }

    [Fact]
    public async Task ConnectInBusyReturnsReadyWithoutTakingAWaitingPlace()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var active = queue.SubmitAsync(NewRequest(), peer);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiting = Enumerable.Range(0, 4).Select(_ => queue.SubmitAsync(NewRequest(), peer)).ToArray();
        fixture.Block = ErrorCode.PredecessorUnresolved;
        try
        {
            var connect = NewRequest("connect");
            var reply = Assert.IsType<OrderCompleted>(await queue.SubmitAsync(connect, Guid.NewGuid()).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("ready", reply.Data.GetProperty("state").GetString());
            Assert.Equal(SessionState.Busy, queue.Read().State);
            Assert.Equal(4, queue.Depth);
            Assert.Equal(1, fixture.Intents);
            Assert.Single(fixture.Started);
        }
        finally
        {
            fixture.Block = null;
            fixture.Release.SetResult();
            await Task.WhenAll(waiting.Prepend(active)).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task AReplayUsesTheOriginalConnectionAndTheCurrentCorrelationId()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var owner = Guid.NewGuid();
        var otherOpenConnection = Guid.NewGuid();
        var original = NewRequest();
        var first = queue.SubmitAsync(original, owner);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var replay = original with { CorrelationId = Guid.NewGuid() };
        var duplicate = queue.SubmitAsync(replay, owner);
        var changed = replay with { Arguments = JsonSerializer.SerializeToElement(new { changed = true }) };
        Assert.Equal(new OrderFailed(changed.CorrelationId, ErrorCode.Conflict), await queue.SubmitAsync(changed, owner));
        var anotherCapability = replay with { Capability = "connect" };
        Assert.Equal(new OrderFailed(anotherCapability.CorrelationId, ErrorCode.Conflict), await queue.SubmitAsync(anotherCapability, owner));
        Assert.Equal(new OrderFailed(changed.CorrelationId, ErrorCode.ResultNotAvailable), await queue.SubmitAsync(changed, otherOpenConnection));

        fixture.Release.SetResult();
        Assert.IsType<OrderCompleted>(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(replay.CorrelationId, Assert.IsType<OrderCompleted>(await duplicate.WaitAsync(TimeSpan.FromSeconds(5))).CorrelationId);
        queue.Abandon(owner);
        Assert.Equal(new OrderFailed(replay.CorrelationId, ErrorCode.ResultNotAvailable), await queue.SubmitAsync(replay, Guid.NewGuid()));
        Assert.Single(fixture.Started);
        Assert.Equal(1, fixture.Intents);

        await queue.CloseAsync();
        var restarted = fixture.Create();
        Assert.Equal(new OrderFailed(replay.CorrelationId, ErrorCode.ResultNotAvailable), await restarted.SubmitAsync(replay, otherOpenConnection));
        Assert.Equal(new OrderFailed(changed.CorrelationId, ErrorCode.ResultNotAvailable), await restarted.SubmitAsync(changed, otherOpenConnection));
        Assert.Equal(2, fixture.Intents);
        Assert.Equal(1, fixture.Writes);
        Assert.Single(fixture.Started);
    }

    [Fact]
    public async Task PermissionIsRecheckedAtHandoffAndDiagnosticsReadWithoutWaiting()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var first = queue.SubmitAsync(NewRequest(), peer);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiting = NewRequest();
        var pending = queue.SubmitAsync(waiting, peer);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Permission = ErrorCode.StartForbidden;
        queue.Observe(SessionState.Ready, fixture.Generation + 1);
        var status = await Task.Run(queue.Read).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SessionState.Busy, status.State);
        Assert.Equal(1, status.QueueDepth);
        Assert.Equal(TimeSpan.FromSeconds(1), status.Age);
        Assert.False(first.IsCompleted);
        Assert.Equal("read", queue.ReadView().Running!.Capability);
        Assert.Equal(fixture.Clock.GetUtcNow().AddSeconds(19), Assert.Single(queue.ReadView().Waiting).ExpiresAt);
        fixture.Release.SetResult();
        Assert.IsType<OrderCompleted>(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(new OrderFailed(waiting.CorrelationId, ErrorCode.StartForbidden), await pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, fixture.Writes);
        Assert.Single(fixture.Started);
    }

    [Theory]
    [InlineData(ErrorCode.PredecessorUnresolved)]
    [InlineData(ErrorCode.ProfileMismatch)]
    [InlineData(ErrorCode.InstallationUnproven)]
    [InlineData(ErrorCode.JournalUnwritable)]
    [InlineData(ErrorCode.NotDispatched)]
    [InlineData(ErrorCode.InvalidArguments)]
    public async Task PreflightRefusalMakesNoJournalWriteOrPlatformCall(ErrorCode expected)
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        Assert.Equal(BlockScope.None, queue.Read().Block);
        var request = NewRequest();
        switch (expected)
        {
            case ErrorCode.PredecessorUnresolved: fixture.Block = expected; break;
            case ErrorCode.ProfileMismatch: fixture.CapabilityBlock = expected; break;
            case ErrorCode.InstallationUnproven: fixture.CapabilityEffect = EffectClass.Montage; break;
            case ErrorCode.JournalUnwritable: fixture.HasSpace = false; break;
            case ErrorCode.NotDispatched: fixture.Generation++; break;
            default: request = request with { Capability = "missing" }; break;
        }
        Assert.Equal(new OrderFailed(request.CorrelationId, expected), await queue.SubmitAsync(request, Guid.NewGuid()));
        var scope = expected is ErrorCode.PredecessorUnresolved or ErrorCode.JournalUnwritable ? BlockScope.Session : BlockScope.None;
        Assert.Equal(scope, queue.Read().Block);
        Assert.Equal(0, fixture.Writes);
        Assert.Empty(fixture.Started);
    }

    [Fact]
    public async Task ASuccessfulIntentClearsTheTemporaryJournalSpaceBlock()
    {
        var fixture = new DispatchFixture { HasSpace = false };
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var refused = NewRequest();
        Assert.Equal(new OrderFailed(refused.CorrelationId, ErrorCode.JournalUnwritable), await queue.SubmitAsync(refused, peer));
        Assert.Equal(BlockScope.Session, queue.Read().Block);
        fixture.HasSpace = true;
        var accepted = queue.SubmitAsync(NewRequest(), peer);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(BlockScope.None, queue.Read().Block);
        fixture.Release.SetResult();
        Assert.IsType<OrderCompleted>(await accepted.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task AnUnsettledExecutionRemainsBlockedAcrossAnObservationOfANewGeneration()
    {
        var fixture = new DispatchFixture { Execution = _ => throw new InvalidOperationException("private platform fault") };
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var request = NewRequest();
        Assert.Equal(new OrderFailed(request.CorrelationId, ErrorCode.OutcomeUnknown),
            await queue.SubmitAsync(request, peer).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(Assert.Single(fixture.Published).Evidence.EffectProven);
        queue.Observe(SessionState.Ready, ++fixture.Generation);
        Assert.Equal(SessionState.ReconciliationRequired, queue.Read().State);
        Assert.Equal(BlockScope.Session, queue.Read().Block);
        var next = NewRequest();
        Assert.Equal(new OrderFailed(next.CorrelationId, ErrorCode.PredecessorUnresolved), await queue.SubmitAsync(next, peer));
        Assert.Single(fixture.Started);

        fixture.Block = null;
        queue.Observe(SessionState.Disconnected, fixture.Generation);
        Assert.Equal(SessionState.Disconnected, queue.Read().State);
    }

    [Fact]
    public async Task AnUnknownOutcomeStopsAdmissionEvenWhileItsJournalWriteIsPending()
    {
        var fixture = new DispatchFixture { Execution = order => Task.FromResult<OrderAnswer>(new OrderFailed(order.RequestId, ErrorCode.OutcomeUnknown)) };
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var late = NewRequest();
        Task<OrderAnswer>? refused = null;
        bool refusedDuringPublication = false;
        fixture.Publication = _ =>
        {
            refused = queue.SubmitAsync(late, peer);
            refusedDuringPublication = refused.IsCompleted;
            return null;
        };
        var active = queue.SubmitAsync(NewRequest(), peer);
        Assert.IsType<OrderFailed>(await active.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.NotNull(refused);
        Assert.True(refusedDuringPublication, "The known-unknown order must stop admission before publication returns.");
        Assert.Equal(new OrderFailed(late.CorrelationId, ErrorCode.PredecessorUnresolved), await refused);
    }

    [Fact]
    public async Task ClientEndDuringPublicationDoesNotReceiveThePublishedAnswer()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var request = NewRequest();
        var active = queue.SubmitAsync(request, peer);
        bool? completedDuringPublication = null;
        fixture.Publication = entry =>
        {
            if (entry.Evidence.ExecutionEnded)
            {
                completedDuringPublication = active.IsCompleted;
                queue.Abandon(peer);
            }
            return null;
        };
        fixture.Release.SetResult();
        Assert.Equal(new OrderFailed(request.CorrelationId, ErrorCode.ResultNotAvailable), await active.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal<bool?>(false, completedDuringPublication);
        Assert.Contains(fixture.Published, entry => entry.Evidence is { ExecutionEnded: true, EffectProven: true });
        Assert.Equal(new("read", null, fixture.Clock.GetUtcNow()), Assert.Single(queue.ReadView().Detached));
    }

    [Theory]
    [InlineData(ErrorCode.OutcomeUnknown, false)]
    [InlineData(ErrorCode.OutcomeUnknown, true)]
    [InlineData(ErrorCode.JournalUnwritable, true)]
    public async Task PublicationFailureDrainsWaitersWithoutAnotherPlatformCall(ErrorCode failure, bool final)
    {
        var fixture = new DispatchFixture();
        fixture.Publication = entry => entry.Evidence.ExecutionEnded == final ? failure : null;
        var queue = fixture.Create();
        var peer = Guid.NewGuid();
        var request = NewRequest();
        var active = queue.SubmitAsync(request, peer);
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiter = NewRequest();
        var waiting = queue.SubmitAsync(waiter, Guid.NewGuid());
        fixture.Release.SetResult();

        if (failure == ErrorCode.JournalUnwritable)
            await Assert.ThrowsAsync<IOException>(() => active.WaitAsync(TimeSpan.FromSeconds(5)));
        else
            Assert.Equal(new OrderFailed(request.CorrelationId, ErrorCode.OutcomeUnknown), await active.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(new OrderFailed(waiter.CorrelationId, ErrorCode.NotDispatched), await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(fixture.Started);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublicationExceptionReportsUnknownAndBlocksTheQueue(bool final)
    {
        var fixture = new DispatchFixture
        {
            Publication = entry => entry.Evidence.ExecutionEnded == final ? throw new IOException("publication failed") : null,
        };
        var queue = fixture.Create();
        var request = NewRequest();
        var active = queue.SubmitAsync(request, Guid.NewGuid());
        var timeout = TimeSpan.FromSeconds(5);
        await fixture.Entered.Task.WaitAsync(timeout);
        var waiter = NewRequest();
        var waiting = queue.SubmitAsync(waiter, Guid.NewGuid());
        fixture.Release.SetResult();

        Assert.Equal(new OrderFailed(request.CorrelationId, ErrorCode.OutcomeUnknown), await active.WaitAsync(timeout));
        Assert.Equal(new OrderFailed(waiter.CorrelationId, ErrorCode.NotDispatched), await waiting.WaitAsync(timeout));
        Assert.Equal(BlockScope.Session, queue.Read().Block);
        Assert.Null(queue.ReadView().Running);
        Assert.Single(fixture.Started);
    }
}
