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
            OrderAnswer? reply = await ExchangeAsync<OrderAnswer>(active, payload, cancellationToken).ConfigureAwait(false);
            if (reply?.CorrelationId != request.CorrelationId)
                Dispose();
            return ConnectionErrors.AfterSend(request.CorrelationId, reply);
        }
        finally
        {
            ReleaseExchange(exchange);
        }
    }

    /// <summary>Requests a measurement once on this stream and never retries a lost answer.</summary>
    public async Task<MeasurementAnswer> SendMeasurementAsync(MeasurementRequest request, CancellationToken cancellationToken)
    {
        if (!BridgeMessageCodec.TryEncode(request, out byte[] payload))
            return new MeasurementFailed(request.CorrelationId, new MeasurementFailure(ErrorCode.InvalidArguments, null));

        var exchange = await AcquireExchangeAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Stream? active = Volatile.Read(ref stream);
            MeasurementAnswer? reply = active is null ? null
                : await ExchangeAsync<MeasurementAnswer>(active, payload, cancellationToken).ConfigureAwait(false);
            if (reply?.CorrelationId != request.CorrelationId)
                Dispose();
            return ConnectionErrors.AfterMeasurementSend(request.CorrelationId, reply);
        }
        finally
        {
            ReleaseExchange(exchange);
        }
    }

    /// <summary>Requests a correlated status once. The caller's deadline includes waiting for the stream.</summary>
    public Task<(StatusReport? Report, ConnectionFailure? Failure)> RequestStatusAsync(StatusRequest request,
        CancellationToken cancellationToken) =>
        RequestAsync<StatusReport>(request, report => report.CorrelationId == request.CorrelationId, cancellationToken);

    /// <summary>Like <see cref="RequestStatusAsync"/>, for the reasons of all blocks.</summary>
    public Task<(DiagnosticsReport? Report, ConnectionFailure? Failure)> RequestDiagnosticsAsync(DiagnosticsRequest request,
        CancellationToken cancellationToken) =>
        RequestAsync<DiagnosticsReport>(request, report => report.CorrelationId == request.CorrelationId, cancellationToken);

    private async Task<(T?, ConnectionFailure?)> RequestAsync<T>(BridgeMessage request, Func<T, bool> answers,
        CancellationToken cancellationToken) where T : BridgeMessage
    {
        var exchange = await AcquireExchangeAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Stream? active = Volatile.Read(ref stream);
            if (active is null)
                return (null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly));

            (T? report, ConnectionFinding finding) = await ExchangeReportAsync(active, request, answers, cancellationToken).ConfigureAwait(false);
            if (report is not null)
                return (report, null);
            Dispose();
            return (null, ConnectionErrors.BeforeFirstOrder(finding));
        }
        finally
        {
            ReleaseExchange(exchange);
        }
    }

    /// <summary>The finding counts only without a report.</summary>
    private static async Task<(T?, ConnectionFinding)> ExchangeReportAsync<T>(Stream active, BridgeMessage request, Func<T, bool> answers,
        CancellationToken cancellationToken) where T : BridgeMessage
    {
        try
        {
            await TransportHandshake.WriteMessageAsync(active, request, cancellationToken).ConfigureAwait(false);
            var reply = await TransportHandshake.ReadMessageAsync(active, cancellationToken).ConfigureAwait(false);
            return (reply.Message is T report && answers(report) ? report : null, ConnectionFinding.InvalidReply);
        }
        catch (OperationCanceledException)
        {
            return (null, ConnectionFinding.SilentUntilDeadline);
        }
        catch (InvalidDataException)
        {
            return (null, ConnectionFinding.InvalidReply);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            return (null, ConnectionFinding.ClosedEarly);
        }
    }

    private static TaskCompletionSource NewExchange() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task<TaskCompletionSource> AcquireExchangeAsync(CancellationToken cancellationToken)
    {
        var exchange = NewExchange();
        while (Interlocked.CompareExchange(ref exchanging, exchange, null) is { } pending)
            await pending.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return exchange;
    }

    private void ReleaseExchange(TaskCompletionSource exchange)
    {
        Volatile.Write(ref exchanging, null);
        exchange.SetResult();
    }

    private static async Task<T?> ExchangeAsync<T>(Stream active, byte[] payload, CancellationToken cancellationToken) where T : BridgeMessage
    {
        try
        {
            await TransportFrame.WriteAsync(active, payload, cancellationToken).ConfigureAwait(false);
            return (await TransportHandshake.ReadMessageAsync(active, cancellationToken).ConfigureAwait(false)).Message as T;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            return null;
        }
    }

    public void Dispose() => Interlocked.Exchange(ref stream, null)?.Dispose();
}
