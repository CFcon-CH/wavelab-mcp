using System.Collections.Concurrent;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using static WaveLab.Mcp.Bridge.Tests.Dispatch.OrderQueueTests;

namespace WaveLab.Mcp.Bridge.Tests.Dispatch;

[Collection(SerialDispatchCollection.Name)]
public sealed class DispatchSoakTests
{
    [Fact]
    public async Task MixedOutcomesBalanceWhileDisconnectCompetesWithHandoff()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var random = new Random(20261231);
        for (int round = 0; round < 16; round++)
        {
            var fixture = new DispatchFixture();
            var queue = fixture.Create();
            var requests = Enumerable.Range(0, 6).Select(_ => NewRequest()).ToArray();
            var peers = requests.Select(_ => Guid.NewGuid()).ToArray();
            Task<OrderAnswer> Submit(int index) => queue.SubmitAsync(requests[index], peers[index]);

            var active = Submit(0);
            await fixture.Entered.Task.WaitAsync(timeout);
            var expiring = Submit(1);
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            var replies = new[] { active, expiring, Submit(2), Submit(3), Submit(4), Submit(5) };
            var overflowing = await replies[5].WaitAsync(timeout);
            Assert.Equal(new OrderFailed(requests[5].CorrelationId, ErrorCode.QueueFull), overflowing);
            Assert.Equal(replies.Length, replies.Count(reply => !reply.IsCompleted) + 1);
            Assert.Equal(4, queue.Depth);

            fixture.Clock.Advance(TimeSpan.FromSeconds(19));
            int cancelled = random.Next(2, 4);
            int racing = 5 - cancelled;
            queue.Abandon(peers[cancelled]);
            var aborted = await replies[cancelled].WaitAsync(timeout);
            var expired = await expiring.WaitAsync(timeout);
            Assert.Equal(new OrderFailed(requests[cancelled].CorrelationId, ErrorCode.NotDispatched), aborted);
            Assert.Equal(new OrderFailed(requests[1].CorrelationId, ErrorCode.ExpiredBeforeDispatch), expired);
            int open = replies.Count(reply => !reply.IsCompleted);
            Assert.Equal(3, open);
            AssertOutcomeCounts([overflowing, aborted, expired], replies.Length - open, 1);

            const string missedHandoff = "Publication and disconnect did not meet at the handoff barrier.";
            int handoffReached = 0;
            using var handoff = new Barrier(2, _ => Volatile.Write(ref handoffReached, 1));

            fixture.Publication = entry =>
            {
                if (entry.Evidence.ExecutionEnded && entry.OperationId == requests[0].OperationId)
                    handoff.SignalAndWait(timeout);
                return null;
            };
            var disconnect = Task.Run(() =>
            {
                if (handoff.SignalAndWait(timeout))
                    queue.Abandon(peers[racing]);
            });
            fixture.Release.SetResult();
            OrderAnswer[] answers;
            try
            {
                answers = await Task.WhenAll(replies).WaitAsync(timeout);
            }
            catch (TimeoutException failure) when (Volatile.Read(ref handoffReached) == 0)
            {
                throw new TimeoutException(missedHandoff, failure);
            }
            Assert.True(Volatile.Read(ref handoffReached) != 0, missedHandoff);
            await disconnect.WaitAsync(timeout);

            Assert.Equal(requests.Select(request => request.CorrelationId), answers.Select(answer => answer.CorrelationId));
            var expectedStarts = new List<Guid> { requests[0].OperationId };
            bool raceAborted = answers[racing] is OrderFailed { Code: ErrorCode.NotDispatched };
            if (!raceAborted)
            {
                Assert.True(answers[racing] is OrderCompleted or OrderFailed { Code: ErrorCode.ResultNotAvailable });
                expectedStarts.Add(requests[racing].OperationId);
            }
            expectedStarts.Add(requests[4].OperationId);
            Assert.Equal(expectedStarts, fixture.Started.Select(order => order.OperationId));
            Assert.Equal(expectedStarts, fixture.Published.Where(entry => entry.Evidence.ExecutionEnded).Select(entry => entry.OperationId));
            Assert.IsType<OrderCompleted>(answers[0]);
            Assert.IsType<OrderCompleted>(answers[4]);
            AssertOutcomeCounts(answers, replies.Length, raceAborted ? 2 : 1);
            Assert.Equal(0, queue.Depth);
            Assert.Null(queue.ReadView().Running);
        }
    }

    private static void AssertOutcomeCounts(OrderAnswer[] answers, int total, int expectedAborted)
    {
        int rejected = answers.Count(answer => answer is OrderFailed { Code: ErrorCode.QueueFull });
        int expired = answers.Count(answer => answer is OrderFailed { Code: ErrorCode.ExpiredBeforeDispatch });
        int aborted = answers.Count(answer => answer is OrderFailed { Code: ErrorCode.NotDispatched });
        int ended = answers.Count(answer => answer is OrderCompleted or OrderFailed { Code: ErrorCode.ResultNotAvailable });
        Assert.Equal(1, rejected);
        Assert.Equal(1, expired);
        Assert.Equal(expectedAborted, aborted);
        Assert.Equal(total, rejected + expired + aborted + ended);
    }

    [Fact]
    public async Task TenThousandOrdersFromFourSourcesHaveExactlyOneAnswerAndOneExecution()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replies = new ConcurrentBag<OrderAnswer>();
        var requests = new ConcurrentBag<OrderRequest>();
        var connections = new[] { Guid.NewGuid(), Guid.NewGuid() };
        int inPlatform = 0;
        fixture.Execution = async order =>
        {
            int concurrent = Interlocked.Increment(ref inPlatform);
            try
            {
                await Task.Yield();
                Assert.Equal(1, concurrent);
                return new OrderCompleted(order.RequestId, order.Arguments);
            }
            finally
            {
                Interlocked.Decrement(ref inPlatform);
            }
        };
        var sources = Enumerable.Range(0, 4).Select(SubmitSourceAsync).ToArray();
        start.SetResult();

        await Task.WhenAll(sources).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(10_000, replies.Count);
        Assert.All(replies, answer => Assert.IsType<OrderCompleted>(answer));
        Assert.Equal(requests.Select(request => request.CorrelationId).Order(), replies.Select(reply => reply.CorrelationId).Order());
        Assert.Equal(requests.Select(request => request.OperationId).Order(), fixture.Started.Select(order => order.OperationId).Order());
        Assert.Equal(10_000, fixture.Writes);
        Assert.Equal(0, queue.Depth);
        await queue.CloseAsync();

        async Task SubmitSourceAsync(int source)
        {
            var random = new Random(20261231 + source);
            await start.Task;
            for (int index = 0; index < 2500; index++)
            {
                if (random.Next(4) == 0)
                    await Task.Yield();
                var request = OrderQueueTests.NewRequest();
                requests.Add(request);
                replies.Add(await queue.SubmitAsync(request, connections[source % connections.Length]));
            }
        }
    }
}
