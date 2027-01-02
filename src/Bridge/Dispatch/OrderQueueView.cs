using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Dispatch;

public sealed partial class OrderQueue
{
    private const int DetachedLimit = 20;

    public void Abandon(Guid connectionId)
    {
        lock (gate)
        {
            abandoned.Add(connectionId);
            foreach (var node in NodesFor(connectionId))
                Remove(node).Refuse(ErrorCode.NotDispatched);
            var own = admitted.Values.OfType<QueuedOrder>().Where(item => item.Order.ConnectionId == connectionId).ToArray();
            var view = snapshot.View;
            foreach (var item in own)
            {
                admitted[item.Order.OperationId] = null;
                if (item.Outcome is { } outcome)
                    view = Remember(view, outcome);
            }
            Update(snapshot with { View = view });
        }
    }

    private void Expire(LinkedListNode<QueuedOrder> node)
    {
        lock (gate)
        {
            if (node.List is null)
                return;
            Remove(node).Refuse(ErrorCode.ExpiredBeforeDispatch);
            RefreshView();
        }
    }

    private IEnumerable<LinkedListNode<QueuedOrder>> NodesFor(Guid connectionId)
    {
        for (var node = waiting.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Order.ConnectionId == connectionId)
                yield return node;
            node = next;
        }
    }

    private QueuedOrder Remove(LinkedListNode<QueuedOrder> node)
    {
        waiting.Remove(node);
        node.Value.Timer!.Dispose();
        return node.Value;
    }

    private void Drain()
    {
        while (waiting.First is { } node)
            Remove(node).Refuse(ErrorCode.NotDispatched);
    }

    private static QueueView Remember(QueueView view, DetachedOrderView outcome) => view with
    {
        Detached = [.. view.Detached.Append(outcome).OrderByDescending(entry => entry.FinishedAt).Take(DetachedLimit)],
    };

    private void RefreshView() => Update(snapshot);

    private void UpdateBlock(BlockScope block)
    {
        if (snapshot.Block != block)
            Update(snapshot with { Block = block, Stamp = clock.GetTimestamp() });
    }

    private void Update(Snapshot current) => Volatile.Write(ref snapshot, current with
    {
        View = current.View with
        {
            Waiting = [.. waiting.Select(item => new WaitingOrderView(item.Order.Capability, item.AcceptedAt + WaitLimit))],
        },
    });

    private static BlockScope Scope(ErrorCode? journalBlock) => journalBlock is null ? BlockScope.None : BlockScope.Session;

    private sealed record Snapshot(SessionState State, long Generation, BlockScope Block, long Stamp, QueueView View);
}
