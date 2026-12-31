using System.Collections.Concurrent;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Tests.Dispatch;

public sealed class DispatchSoakTests
{
    [Fact]
    public async Task TenThousandOrdersFromFourSourcesHaveExactlyOneAnswerAndOneExecution()
    {
        var fixture = new DispatchFixture();
        IOrderQueue queue = fixture.Create();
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
