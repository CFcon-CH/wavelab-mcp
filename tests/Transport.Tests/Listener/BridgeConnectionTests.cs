using System.Reflection;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Transport.Listener;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Tests.Listener;

public sealed class BridgeConnectionTests
{
    [Theory]
    [InlineData("{\"type\":\"unknown\",\"protocol_version\":2}")]
    [InlineData("{\"type\":\"hello\",\"protocol_version\":2}")]
    public async Task BadApplicationMessageNeverReachesTheDispatcher(string json)
    {
        using var encoded = new MemoryStream();
        await TransportFrame.WriteAsync(encoded, System.Text.Encoding.UTF8.GetBytes(json), CancellationToken.None);
        encoded.Position = 0;
        Guid connection = Guid.NewGuid();
        var ended = new List<Guid>();
        await ServeAsync(encoded, connection, (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"), ended.Add);
        Assert.Equal([connection], ended);
    }

    [Fact]
    public async Task StatusRequestReceivesAReplyWithTheOriginalCorrelation()
    {
        Guid correlation = Guid.NewGuid();
        Guid connection = Guid.NewGuid();
        using var encoded = new MemoryStream();
        Assert.True(BridgeMessageCodec.TryEncode(new StatusRequest(correlation), out byte[] request));
        await TransportFrame.WriteAsync(encoded, request, CancellationToken.None);
        int received = 0;
        using var duplex = new Transcript(encoded.ToArray());
        await ServeAsync(duplex, connection, (id, message, _) =>
        {
            Assert.Equal(connection, id);
            Assert.Equal(correlation, Assert.IsType<StatusRequest>(message).CorrelationId);
            received++;
            return ValueTask.FromResult<BridgeMessage>(new StatusReport(correlation,
                new SessionStatus(SessionState.Disconnected, TimeSpan.Zero, 0, 0, BlockScope.None, new("test", "synthetic"))));
        });
        Assert.Equal(1, received);
        using var reply = new MemoryStream(duplex.Written);
        var report = Assert.IsType<StatusReport>(BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(reply, CancellationToken.None)).Message);
        Assert.Equal(correlation, report.CorrelationId);
    }

    [Fact]
    public async Task DiagnosticsRequestReachesTheDispatcherAndIsAnswered()
    {
        var request = new DiagnosticsRequest(Guid.NewGuid());
        using var encoded = new MemoryStream();
        Assert.True(BridgeMessageCodec.TryEncode(request, out byte[] payload));
        await TransportFrame.WriteAsync(encoded, payload, CancellationToken.None);
        using var duplex = new Transcript(encoded.ToArray());
        await ServeAsync(duplex, Guid.NewGuid(), (_, message, _) =>
        {
            Assert.Equal(request, message);
            return ValueTask.FromResult<BridgeMessage>(new DiagnosticsReport(request.CorrelationId, null, []));
        });
        using var reply = new MemoryStream(duplex.Written);
        Assert.Equal(request.CorrelationId, Assert.IsType<DiagnosticsReport>(
            BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(reply, CancellationToken.None)).Message).CorrelationId);
    }

    [Fact]
    public async Task MeasurementRequestIsDispatchedOnceAndReceivesExactlyOneReply()
    {
        var request = new MeasurementRequest(Guid.NewGuid(), "synthetic.wav");
        var answer = new MeasurementFailed(request.CorrelationId, new MeasurementFailure(ErrorCode.MeasurementOff, null));
        using var encoded = new MemoryStream();
        Assert.True(BridgeMessageCodec.TryEncode(request, out byte[] payload));
        await TransportFrame.WriteAsync(encoded, payload, CancellationToken.None);
        using var duplex = new Transcript(encoded.ToArray());
        Guid connection = Guid.NewGuid();
        int received = 0;
        await ServeAsync(duplex, connection, (id, message, _) =>
        {
            Assert.Equal(connection, id);
            Assert.Equal(request, Assert.IsType<MeasurementRequest>(message));
            received++;
            return ValueTask.FromResult<BridgeMessage>(answer);
        });
        Assert.Equal(1, received);
        using var reply = new MemoryStream(duplex.Written);
        byte[] frame = await TransportFrame.ReadAsync(reply, CancellationToken.None);
        Assert.Equal(answer, Assert.IsType<MeasurementFailed>(BridgeMessageCodec.Decode(frame).Message));
        Assert.Equal(reply.Length, reply.Position);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheEndIsReportedOnceWhileTheRequestRunsAndNothingElseIsDispatched(int requests)
    {
        Guid connection = Guid.NewGuid();
        using var encoded = new MemoryStream();
        for (int i = 0; i < requests; i++)
        {
            Assert.True(BridgeMessageCodec.TryEncode(new StatusRequest(Guid.NewGuid()), out byte[] payload));
            await TransportFrame.WriteAsync(encoded, payload, CancellationToken.None);
        }
        using var duplex = new Transcript(encoded.ToArray());
        var answer = new TaskCompletionSource<BridgeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new List<Guid>();
        int dispatches = 0;
        Task serving = ServeAsync(duplex, connection, (_, _, _) =>
        {
            dispatches++;
            return new ValueTask<BridgeMessage>(answer.Task);
        }, ended.Add);
        Assert.Equal([connection], ended);
        Assert.False(serving.IsCompleted);
        answer.SetResult(new Hello());
        await serving.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([connection], ended);
        Assert.Equal(1, dispatches);
        Assert.Empty(duplex.Written);
    }

    [Fact]
    public async Task AFailedDispatchStillReportsTheEndOnce()
    {
        Guid connection = Guid.NewGuid();
        using var encoded = new MemoryStream();
        Assert.True(BridgeMessageCodec.TryEncode(new StatusRequest(Guid.NewGuid()), out byte[] payload));
        await TransportFrame.WriteAsync(encoded, payload, CancellationToken.None);
        encoded.Position = 0;
        var ended = new List<Guid>();
        await Assert.ThrowsAsync<TimeoutException>(() => ServeAsync(encoded, connection,
            (_, _, _) => ValueTask.FromException<BridgeMessage>(new TimeoutException()), ended.Add));
        Assert.Equal([connection], ended);
    }

    [Fact]
    public async Task AClientThatDoesNotReadCannotHoldUpTheStop()
    {
        using var encoded = new MemoryStream();
        Assert.True(BridgeMessageCodec.TryEncode(new StatusRequest(Guid.NewGuid()), out byte[] payload));
        await TransportFrame.WriteAsync(encoded, payload, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        using var stuck = new StuckStream(encoded.ToArray(), stop.Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ServeAsync(stuck, Guid.NewGuid(),
            (_, _, _) => ValueTask.FromResult<BridgeMessage>(new Hello()), stop: stop.Token).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task ASecondRequestSentTooEarlyIsNotDispatchedAfterAnImmediateAnswer()
    {
        using var duplex = new Transcript(await RequestsAsync(2));
        Guid connection = Guid.NewGuid();
        var ended = new List<Guid>();
        int dispatches = 0;
        await ServeAsync(duplex, connection, (_, _, _) =>
        {
            dispatches++;
            return ValueTask.FromResult<BridgeMessage>(new Hello());
        }, ended.Add);
        Assert.Equal(1, dispatches);
        Assert.Equal([connection], ended);
        Assert.Empty(duplex.Written);
    }

    [Fact]
    public async Task ALateFailureOfAnAbandonedRequestIsObserved()
    {
        string marker = Guid.NewGuid().ToString();
        int unobserved = 0;
        void Note(object? sender, UnobservedTaskExceptionEventArgs late)
        {
            if (late.Exception.ToString().Contains(marker, StringComparison.Ordinal))
                Interlocked.Increment(ref unobserved);
        }
        TaskScheduler.UnobservedTaskException += Note;
        try
        {
            WeakReference request = await AbandonRequestAsync(marker);
            // Ordinary allocations bring the collection that reports unobserved failures.
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (request.IsAlive && waited.Elapsed < TimeSpan.FromSeconds(10))
            {
                GC.KeepAlive(new byte[1 << 20]);
                await Task.Yield();
            }
            GC.WaitForPendingFinalizers();
            Assert.False(request.IsAlive);
            Assert.Equal(0, unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Note;
        }
    }

    private static async Task<WeakReference> AbandonRequestAsync(string marker)
    {
        using var duplex = new Transcript(await RequestsAsync(1));
        using var stop = new CancellationTokenSource();
        var answer = new TaskCompletionSource<BridgeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task serving = ServeAsync(duplex, Guid.NewGuid(), (_, _, _) => new ValueTask<BridgeMessage>(answer.Task), stop: stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving.WaitAsync(TimeSpan.FromSeconds(5)));
        // WaitAsync ends its waiter before it detaches from the task. A failure in between would be observed by it.
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        answer.SetException(new InvalidOperationException(marker));
        return new WeakReference(answer.Task);
    }

    private static async Task<byte[]> RequestsAsync(int count)
    {
        using var encoded = new MemoryStream();
        for (int i = 0; i < count; i++)
        {
            Assert.True(BridgeMessageCodec.TryEncode(new StatusRequest(Guid.NewGuid()), out byte[] payload));
            await TransportFrame.WriteAsync(encoded, payload, CancellationToken.None);
        }
        return encoded.ToArray();
    }

    private sealed class StuckStream(byte[] bytes, Action onWrite) : MemoryStream(bytes)
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            onWrite();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private static Task ServeAsync(Stream stream, Guid id, Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch,
        Action<Guid>? ended = null, CancellationToken stop = default)
    {
        Type? type = typeof(TransportFrame).Assembly.GetType("WaveLab.Mcp.Transport.Listener.BridgeConnection");
        Assert.NotNull(type);
        MethodInfo? method = type.GetMethod("ServeAsync");
        Assert.NotNull(method);
        return (Task)method.Invoke(null, [stream, id, dispatch, new ConnectionReports(_ => { }, ended ?? (_ => { })), stop])!;
    }

    private sealed class Transcript(byte[] bytes) : MemoryStream(bytes)
    {
        private readonly MemoryStream output = new();
        public byte[] Written => output.ToArray();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            output.WriteAsync(buffer, cancellationToken);
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                output.Dispose();
            base.Dispose(disposing);
        }
    }
}
