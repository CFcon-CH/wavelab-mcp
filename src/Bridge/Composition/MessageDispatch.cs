using WaveLab.Mcp.Bridge.Diagnostics;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Listener;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Connects the transport with the queue and the measuring, and remembers what only the window shows.</summary>
internal sealed class MessageDispatch(OrderQueue queue, BridgeDiagnostics diagnostics, MeasurementService measuring, TimeProvider clock)
{
    private readonly Lock gate = new();

    /// <summary>Each source is cancelled when its connection ends.</summary>
    private readonly Dictionary<Guid, CancellationTokenSource> connections = [];
    private LastFailure? lastFailure;

    public ConnectionReports Reports => new(Begin, End);

    public int Connections
    {
        get
        {
            lock (gate)
                return connections.Count;
        }
    }

    public LastFailure? LastFailure => Volatile.Read(ref lastFailure);

    public async ValueTask<BridgeMessage> HandleAsync(Guid connection, BridgeMessage message, CancellationToken cancellationToken) => message switch
    {
        StatusRequest status => diagnostics.Answer(status),
        DiagnosticsRequest diagnosis => Diagnose(diagnosis),
        OrderRequest order => await SubmitAsync(connection, order).ConfigureAwait(false),
        MeasurementRequest measurement => await MeasureAsync(connection, measurement, cancellationToken).ConfigureAwait(false),
        // The transport ends the connection of a client that sends anything else.
        _ => throw new InvalidDataException("Not a request of a client."),
    };

    /// <summary>Measuring is no order. Neither a block of the session nor the permission for orders applies to it.</summary>
    private DiagnosticsReport Diagnose(DiagnosticsRequest request)
    {
        var report = diagnostics.Answer(request);
        bool on = measuring.IsOn;
        var own = new CapabilityFinding(CapabilityName.MeasureLoudness, on ? null : new BlockFinding(ErrorCode.MeasurementOff), on);
        return report with { Capabilities = [.. report.Capabilities.Where(finding => finding.Name != own.Name), own] };
    }

    /// <summary>
    /// Ends with its connection, because nobody could receive the answer. Otherwise it would keep the place of the connection in
    /// the listener and the only place for measuring.
    /// </summary>
    private async Task<MeasurementAnswer> MeasureAsync(Guid connection, MeasurementRequest request, CancellationToken stopping)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stopping, EndOf(connection));
        return await measuring.MeasureAsync(request, end.Token).ConfigureAwait(false);
    }

    private async Task<OrderAnswer> SubmitAsync(Guid connection, OrderRequest order)
    {
        var answer = await queue.SubmitAsync(order, connection).ConfigureAwait(false);
        // The queue keeps the outcome of a client that has left. Its cancelled orders are no failure to show.
        if (answer is OrderFailed failed && IsConnected(connection))
            Volatile.Write(ref lastFailure, new LastFailure(failed.Code, clock.GetUtcNow()));
        return answer;
    }

    private bool IsConnected(Guid connection)
    {
        lock (gate)
            return connections.ContainsKey(connection);
    }

    private CancellationToken EndOf(Guid connection)
    {
        lock (gate)
            return connections[connection].Token;
    }

    private void Begin(Guid connection)
    {
        lock (gate)
            connections.Add(connection, new CancellationTokenSource());
    }

    private void End(Guid connection)
    {
        CancellationTokenSource? ended;
        lock (gate)
            connections.Remove(connection, out ended);
        queue.Abandon(connection);
        // The transport reports each end once and only after the begin.
        ended!.Cancel();
        ended.Dispose();
    }
}
