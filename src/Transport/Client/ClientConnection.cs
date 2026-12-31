using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Client;

/// <summary>One admitted stream. It never resubmits an unclear order or opens another connection.</summary>
public sealed class ClientConnection : IDisposable
{
    private Stream? stream;
    private TaskCompletionSource? exchanging;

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
        var exchange = NewExchange();
        if (Interlocked.CompareExchange(ref exchanging, exchange, null) is not null)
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
            ReleaseExchange(exchange);
        }
    }

    /// <summary>Requests a correlated status once. The caller's deadline includes waiting for the stream.</summary>
    public async Task<(StatusReport? Report, ConnectionFailure? Failure)> RequestStatusAsync(StatusRequest request,
        CancellationToken cancellationToken)
    {
        var exchange = NewExchange();
        while (Interlocked.CompareExchange(ref exchanging, exchange, null) is { } pending)
            await pending.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Stream? active = Volatile.Read(ref stream);
            if (active is null)
                return (null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly));

            return await ExchangeStatusAsync(active, request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseExchange(exchange);
        }
    }

    private async Task<(StatusReport?, ConnectionFailure?)> ExchangeStatusAsync(Stream active, StatusRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            await TransportHandshake.WriteMessageAsync(active, request, cancellationToken).ConfigureAwait(false);
            var reply = await TransportHandshake.ReadMessageAsync(active, cancellationToken).ConfigureAwait(false);
            if (reply.Message is StatusReport report && report.CorrelationId == request.CorrelationId)
                return (report, null);
            return DisconnectStatus(ConnectionFinding.InvalidReply);
        }
        catch (OperationCanceledException)
        {
            return DisconnectStatus(ConnectionFinding.SilentUntilDeadline);
        }
        catch (InvalidDataException)
        {
            return DisconnectStatus(ConnectionFinding.InvalidReply);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            return DisconnectStatus(ConnectionFinding.ClosedEarly);
        }
    }

    private (StatusReport?, ConnectionFailure?) DisconnectStatus(ConnectionFinding reason)
    {
        Dispose();
        return (null, ConnectionErrors.BeforeFirstOrder(reason));
    }

    private static TaskCompletionSource NewExchange() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void ReleaseExchange(TaskCompletionSource exchange)
    {
        Volatile.Write(ref exchanging, null);
        exchange.SetResult();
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
