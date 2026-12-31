using System.Text.Json;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.Tests.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Contracts.Tests.Deadlines;

/// <summary>
/// Measures from the client sending a call until it has decoded the answer, on the controlled clock:
/// encode, queue wait, execution, read-back, encode, decode. The stages are driven here because the queue
/// and the bridge do not exist yet. This checks the budget. It is no measurement of WaveLab.
/// </summary>
public sealed class ClientRoundTripTests
{
    private static readonly TimeSpan OneMillisecond = TimeSpan.FromMilliseconds(1);
    private readonly ManualClock clock = new();
    private readonly FakePlatform platform;

    public ClientRoundTripTests() => platform = new FakePlatform(clock) { Behaviour = PlatformBehaviour.AnswerLate };

    [Fact]
    public async Task TheSlowestAllowedOrderAnswersBeforeTheBuffer()
    {
        Measurement measured = await Measure(LimitOf(DeadlineKind.QueueWait) - OneMillisecond,
            LimitOf(DeadlineKind.Execution) - OneMillisecond, LimitOf(DeadlineKind.Verification) - OneMillisecond);

        Assert.IsType<OrderCompleted>(measured.Answer);
        Assert.Equal(DeadlineTable.WorkBudget - 3 * OneMillisecond, measured.Elapsed);
        Assert.True(LimitOf(DeadlineKind.ClientCall) - measured.Elapsed >= LimitOf(DeadlineKind.ClientBuffer));
        Assert.Equal(2, platform.Calls);
    }

    [Fact]
    public async Task AnOrderExpiringInTheQueueNeverReachesThePlatform()
    {
        Measurement measured = await Measure(LimitOf(DeadlineKind.QueueWait), TimeSpan.Zero, TimeSpan.Zero);

        AssertFailed(ErrorCode.ExpiredBeforeDispatch, LimitOf(DeadlineKind.QueueWait), measured);
        Assert.Equal(0, platform.Calls);
    }

    [Fact]
    public async Task ALateExecutionIsAnsweredInTimeAndNotRepeated()
    {
        Measurement measured = await Measure(TimeSpan.Zero, TimeSpan.FromMinutes(5), TimeSpan.Zero);

        AssertFailed(ErrorCode.OutcomeUnknown, LimitOf(DeadlineKind.Execution), measured);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, platform.Calls);
    }

    [Fact]
    public async Task ReadBackCountsAgainstTheVerificationDeadline()
    {
        Measurement measured = await Measure(TimeSpan.Zero, OneMillisecond, LimitOf(DeadlineKind.Verification));

        AssertFailed(ErrorCode.OutcomeUnknown, OneMillisecond + LimitOf(DeadlineKind.Verification), measured);
        Assert.Equal((1, 1), (platform.Executions, platform.ReadyChecks));
    }

    private sealed record Measurement(OrderAnswer Answer, TimeSpan Elapsed);

    private static TimeSpan LimitOf(DeadlineKind kind) => DeadlineTable.Get(kind).Limit;

    private static void AssertFailed(ErrorCode code, TimeSpan elapsed, Measurement measured)
    {
        Assert.Equal(code, Assert.IsType<OrderFailed>(measured.Answer).Code);
        Assert.Equal(elapsed, measured.Elapsed);
        Assert.True(measured.Elapsed < LimitOf(DeadlineKind.ClientCall));
    }

    private async Task<Measurement> Measure(TimeSpan queued, TimeSpan execution, TimeSpan readBack)
    {
        long sent = clock.GetTimestamp();
        var request = Transfer(new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "montage_overview", JsonElement.Parse("{}")));

        ErrorCode? error = await Work(queued, execution, readBack);
        OrderAnswer answer = error is { } code
            ? new OrderFailed(request.CorrelationId, code)
            : new OrderCompleted(request.CorrelationId, JsonElement.Parse("{}"));

        OrderAnswer received = Transfer(answer);
        Assert.Equal(request.CorrelationId, received.CorrelationId);
        return new Measurement(received, clock.GetElapsedTime(sent));
    }

    private async Task<ErrorCode?> Work(TimeSpan queued, TimeSpan execution, TimeSpan readBack)
    {
        var wait = new Deadline(DeadlineKind.QueueWait, clock);
        clock.Advance(queued);
        if (wait.IsExpired)
            return FailureEvents.Get(FailureKind.QueueWaitExpired).Code;
        if (!await InTime(DeadlineKind.Execution, execution, () => platform.ExecuteAsync(PortValuesTests.Order)))
            return FailureEvents.Get(FailureKind.ExecutionExpired).Code;
        return await InTime(DeadlineKind.Verification, readBack, platform.CheckReadyAsync)
            ? null
            : FailureEvents.Get(FailureKind.VerificationExpired).Code;
    }

    private async Task<bool> InTime(DeadlineKind kind, TimeSpan duration, Func<Task<PlatformReply>> call)
    {
        var deadline = new Deadline(kind, clock);
        platform.Delay = duration;
        Task<PlatformReply> reply = call();
        clock.Advance(duration < LimitOf(kind) ? duration : LimitOf(kind));
        if (deadline.IsExpired)
            return false;
        // Real time on purpose: a deadline that never expires must fail the test instead of hanging it.
        return (await reply.WaitAsync(TimeSpan.FromSeconds(10))).Error is null;
    }

    private static T Transfer<T>(T message) where T : BridgeMessage
    {
        Assert.True(BridgeMessageCodec.TryEncode(message, out byte[] payload));
        return Assert.IsType<T>(BridgeMessageCodec.Decode(payload).Message, exactMatch: false);
    }
}
