using System.Reflection;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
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
        await ServeAsync(encoded, Guid.NewGuid(), (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"));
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

    private static Task ServeAsync(Stream stream, Guid id, Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch)
    {
        Type? type = typeof(TransportFrame).Assembly.GetType("WaveLab.Mcp.Transport.Listener.BridgeConnection");
        Assert.NotNull(type);
        MethodInfo? method = type.GetMethod("ServeAsync");
        Assert.NotNull(method);
        return (Task)method.Invoke(null, [stream, id, dispatch, CancellationToken.None])!;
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
