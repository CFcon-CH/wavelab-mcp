using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>The one queue of the bridge, first in, first out over all connections.</summary>
public interface IOrderQueue
{
    /// <summary>Waiting orders, without the running one.</summary>
    int Depth { get; }

    /// <summary>Completes with the only answer to this order. A refusal is an answer, not an exception.</summary>
    Task<OrderAnswer> SubmitAsync(OrderRequest request, Guid connectionId);

    /// <summary>The connection has ended. Its waiting orders are not dispatched, a running one continues.</summary>
    void Abandon(Guid connectionId);

    /// <summary>Accepts and dispatches nothing more and answers all waiting orders.</summary>
    Task CloseAsync();
}
