using System.Reflection;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Tests.Client;

public sealed class ClientConnectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyACorrelatedReplyConfirmsTheOrder(bool matching)
    {
        var id = Guid.NewGuid();
        JsonElement document = JsonSerializer.SerializeToElement(new { count = 1 });
        var request = new OrderRequest(id, Guid.NewGuid(), "synthetic", document);
        using var incoming = new MemoryStream();
        Assert.True(BridgeMessageCodec.TryEncode(new OrderCompleted(matching ? id : Guid.NewGuid(), document), out byte[] answer));
        await TransportFrame.WriteAsync(incoming, answer, CancellationToken.None);
        using var stream = new Transcript(incoming.ToArray());

        Type? type = typeof(TransportFrame).Assembly.GetType("WaveLab.Mcp.Transport.Client.ClientConnection");
        Assert.NotNull(type);
        var ctor = type.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(Stream), typeof(Guid)], null);
        Assert.NotNull(ctor);
        using var connection = Assert.IsAssignableFrom<IDisposable>(ctor.Invoke([stream, Guid.NewGuid()]));
        var send = type.GetMethod("SendOrderAsync");
        Assert.NotNull(send);
        var result = await (Task<OrderAnswer>)send.Invoke(connection, [request, CancellationToken.None])!;
        if (matching)
            Assert.Equal(id, Assert.IsType<OrderCompleted>(result).CorrelationId);
        else
            Assert.Equal(new OrderFailed(id, ErrorCode.OutcomeUnknown), result);
        using var outbound = new MemoryStream(stream.Written);
        var sent = Assert.IsType<OrderRequest>(BridgeMessageCodec.Decode(
            await TransportFrame.ReadAsync(outbound, CancellationToken.None)).Message);
        Assert.Equal(id, sent.CorrelationId);
        Assert.Equal(outbound.Length, outbound.Position);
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
