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
    [InlineData("{\"type\":\"unknown\",\"protocol_version\":1}")]
    [InlineData("{\"type\":\"hello\",\"protocol_version\":1}")]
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
