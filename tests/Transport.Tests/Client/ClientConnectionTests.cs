using System.Reflection;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Client;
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

        using var connection = Connect(stream);
        var result = await connection.SendOrderAsync(request, CancellationToken.None);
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

    [Fact]
    public async Task LostReplyClosesTheStreamAndDoesNotResendTheOrder()
    {
        using var stream = new Transcript([]);
        using var connection = Connect(stream);
        var order = Request(0);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.OutcomeUnknown), await connection.SendOrderAsync(order, CancellationToken.None));
        int firstWrite = stream.Written.Length;
        Assert.True(firstWrite > 0);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.NotDispatched), await connection.SendOrderAsync(order, CancellationToken.None));
        Assert.Equal(firstWrite, stream.Written.Length);
    }

    [Fact]
    public async Task OversizedOrderIsLocallyRefusedWithoutWritingItsHeader()
    {
        using var stream = new Transcript([]);
        using var connection = Connect(stream);
        var order = Request(BridgeProtocol.MaxMessageBytes);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.PayloadTooLarge), await connection.SendOrderAsync(order, CancellationToken.None));
        Assert.Empty(stream.Written);
    }

    [Fact]
    public async Task CancellationAfterWriteDoesNotReleaseAnUnknownOrderForRetry()
    {
        using var sent = new CancellationTokenSource();
        using var stream = new Transcript([], sent.Cancel);
        using var connection = Connect(stream);
        var order = Request(0);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.OutcomeUnknown), await connection.SendOrderAsync(order, sent.Token));
        Assert.True(sent.IsCancellationRequested);
        Assert.True(stream.Written.Length > sizeof(uint));
    }

    [Fact]
    public async Task ASecondOrderCannotWriteIntoAnUnfinishedExchange()
    {
        using var stream = new GatedStream();
        using var connection = Connect(stream);
        var first = Request(0);
        var other = Request(0);
        var pending = connection.SendOrderAsync(first, CancellationToken.None);
        Assert.Equal(1, stream.Writes);
        try
        {
            Assert.Equal(new OrderFailed(other.CorrelationId, ErrorCode.NotDispatched),
                await connection.SendOrderAsync(other, CancellationToken.None));
            Assert.Equal(1, stream.Writes);
        }
        finally
        {
            stream.Resume.TrySetResult();
        }
        Assert.Equal(new OrderFailed(first.CorrelationId, ErrorCode.OutcomeUnknown), await pending);
        Assert.Equal(2, stream.Writes);
    }

    private sealed class GatedStream : MemoryStream
    {
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Writes { get; private set; }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writes++;
            await Resume.Task.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }

    private static OrderRequest Request(int length) => new(Guid.NewGuid(), Guid.NewGuid(), "synthetic",
        JsonSerializer.SerializeToElement(new string('s', length)));

    private static ClientConnection Connect(Stream stream)
    {
        var constructor = typeof(ClientConnection).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(Stream), typeof(Guid)], null);
        return Assert.IsType<ClientConnection>(constructor!.Invoke([stream, Guid.NewGuid()]));
    }

    private sealed class Transcript(byte[] bytes, Action? afterPayload = null) : MemoryStream(bytes)
    {
        private readonly MemoryStream output = new();
        public byte[] Written => output.ToArray();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await output.WriteAsync(buffer, cancellationToken);
            if (output.Length > sizeof(uint))
                afterPayload?.Invoke();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                output.Dispose();
            base.Dispose(disposing);
        }
    }
}
