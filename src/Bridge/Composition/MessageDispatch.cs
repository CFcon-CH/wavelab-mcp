using WaveLab.Mcp.Bridge.Diagnostics;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Listener;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Connects the transport with the queue and remembers what only the window shows.</summary>
internal sealed class MessageDispatch(OrderQueue queue, BridgeDiagnostics diagnostics, TimeProvider clock)
{
    private readonly Lock gate = new();
    private readonly HashSet<Guid> connections = [];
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
        DiagnosticsRequest diagnosis => diagnostics.Answer(diagnosis),
        OrderRequest order => await SubmitAsync(connection, order).ConfigureAwait(false),
        // The transport ends the connection of a client that sends anything else.
        _ => throw new InvalidDataException("Not a request of a client."),
    };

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
            return connections.Contains(connection);
    }

    private void Begin(Guid connection)
    {
        lock (gate)
            connections.Add(connection);
    }

    private void End(Guid connection)
    {
        lock (gate)
            connections.Remove(connection);
        queue.Abandon(connection);
    }
}
