using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Client;

/// <summary>One admitted stream. It never resubmits an unclear order or opens another connection.</summary>
public sealed class ClientConnection : IDisposable
{
    private Stream? stream;
    private int exchanging;

    internal ClientConnection(Stream stream, Guid id)
    {
        this.stream = stream;
        Id = id;
    }

    public Guid Id { get; }

    public async Task<OrderAnswer> SendOrderAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        if (!BridgeMessageCodec.TryEncode(request, out byte[] payload))
            return new OrderFailed(request.CorrelationId, ErrorCode.PayloadTooLarge);
        if (Interlocked.Exchange(ref exchanging, 1) != 0)
            return new OrderFailed(request.CorrelationId, ErrorCode.NotDispatched);
        try
        {
            Stream? active = Volatile.Read(ref stream);
            if (active is null)
                return new OrderFailed(request.CorrelationId, ErrorCode.NotDispatched);
            cancellationToken.ThrowIfCancellationRequested();
            OrderAnswer? reply = await ExchangeAsync(active, payload, cancellationToken).ConfigureAwait(false);
            if (reply?.CorrelationId != request.CorrelationId)
                Dispose();
            return ConnectionErrors.AfterSend(request.CorrelationId, reply);
        }
        finally
        {
            Volatile.Write(ref exchanging, 0);
        }
    }

    private static async Task<OrderAnswer?> ExchangeAsync(Stream active, byte[] payload, CancellationToken cancellationToken)
    {
        try
        {
            await TransportFrame.WriteAsync(active, payload, cancellationToken).ConfigureAwait(false);
            return (await TransportHandshake.ReadMessageAsync(active, cancellationToken).ConfigureAwait(false)).Message as OrderAnswer;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            return null;
        }
    }

    public void Dispose() => Interlocked.Exchange(ref stream, null)?.Dispose();
}
