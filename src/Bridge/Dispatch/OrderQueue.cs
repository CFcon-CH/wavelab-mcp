using System.Text.Json;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Dispatch;

/// <summary>One queue per Bridge. Only the active reservation can enter a capability.</summary>
public sealed class OrderQueue : IOrderQueue, IStatusSource
{
    private const int Capacity = 4;
    private const int DetachedLimit = 20;
    private static readonly TimeSpan WaitLimit = DeadlineTable.Get(DeadlineKind.QueueWait).Limit;
    private static readonly JsonElement Connecting = JsonSerializer.SerializeToElement(new { state = "connecting" });
    private static readonly JsonElement Ready = JsonSerializer.SerializeToElement(new { state = "ready" });
    private readonly Lock gate = new();
    private readonly ICapabilityRegistry capabilities;
    private readonly IDispatchPermission permission;
    private readonly TimeProvider clock;
    private readonly OrderDispatch dispatch;
    private readonly BridgeBuildInfo build = BridgeBuildInfo.Current;
    private readonly LinkedList<QueuedOrder> waiting = new();
    private readonly Dictionary<Guid, QueuedOrder?> admitted = [];
    private readonly HashSet<Guid> abandoned = [];
    private Snapshot snapshot;
    private QueuedOrder? active;
    private bool closed;

    public OrderQueue(IJournal journal, ICapabilityRegistry capabilities, IDispatchPermission permission, TimeProvider clock,
        SessionState initialState, long generation)
    {
        this.capabilities = capabilities;
        this.permission = permission;
        this.clock = clock;
        dispatch = new OrderDispatch(journal, permission, clock);
        snapshot = new Snapshot(initialState, generation, Scope(dispatch.FindBlock()), clock.GetTimestamp(), new QueueView(Capacity, null, [], []));
    }

    public int Depth => ReadView().Waiting.Length;

    public QueueView ReadView() => Volatile.Read(ref snapshot).View;

    public SessionStatus Read()
    {
        var current = Volatile.Read(ref snapshot);
        return new SessionStatus(current.State, clock.GetElapsedTime(current.Stamp), current.Generation, current.View.Waiting.Length, current.Block, build);
    }

    /// <summary>Accept a local observation, never an observation from a client. Generation alone does not release a block.</summary>
    public void Observe(SessionState state, long generation)
    {
        lock (gate)
        {
            if (active is not null)
                return;
            var block = dispatch.FindBlock();
            var observed = snapshot.State == SessionState.ReconciliationRequired && block is not null ? snapshot.State : state;
            Update(snapshot with { State = observed, Generation = generation, Block = Scope(block), Stamp = clock.GetTimestamp() });
        }
    }

    public Task<OrderAnswer> SubmitAsync(OrderRequest request, Guid connectionId)
    {
        lock (gate)
        {
            if (admitted.TryGetValue(request.OperationId, out var prior))
                return Replay(request, connectionId, prior);
            if (closed || abandoned.Contains(connectionId))
                return Refusal(request, ErrorCode.NotDispatched);
            if (snapshot.State == SessionState.ReconciliationRequired)
                return Refusal(request, ErrorCode.PredecessorUnresolved);
            bool connect = request.Capability == "connect";
            if (!CanAccept(connect))
                return Refusal(request, ErrorCode.NotReady);
            if (!connect && waiting.Count == Capacity)
                return Refusal(request, ErrorCode.QueueFull);
            if (request.Arguments.ValueKind == JsonValueKind.Undefined || capabilities.Find(request.Capability) is not { } capability)
                return Refusal(request, ErrorCode.InvalidArguments);

            var order = new Order(Guid.NewGuid(), request.OperationId, connectionId, snapshot.Generation, capability.Name, capability.Effect,
                request.Arguments.Clone());
            var item = new QueuedOrder(request, order, capability, clock.GetUtcNow(), clock.GetTimestamp());
            admitted.Add(order.OperationId, item);
            if (connect && snapshot.State != SessionState.Disconnected)
                CompleteConnect(item);
            else if (active is null)
            {
                if (Start(item) && connect)
                    return Acknowledge(request);
            }
            else
            {
                var node = waiting.AddLast(item);
                item.Timer = clock.CreateTimer(_ => Expire(node), null, WaitLimit, Timeout.InfiniteTimeSpan);
                RefreshView();
            }
            return item.AnswerAsync(request.CorrelationId);
        }
    }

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

    public Task CloseAsync()
    {
        lock (gate)
        {
            closed = true;
            Drain();
            RefreshView();
        }
        return Task.CompletedTask;
    }

    private bool CanAccept(bool connect) => snapshot.State switch
    {
        SessionState.Ready or SessionState.Busy => true,
        SessionState.Disconnected => connect,
        _ => false,
    };

    private void CompleteConnect(QueuedOrder item)
    {
        // While busy, the open intent belongs to the current execution, not a second activation.
        if (snapshot.State == SessionState.Ready && dispatch.FindBlock() is { } refusal)
        {
            UpdateBlock(BlockScope.Session);
            item.Refuse(refusal);
            return;
        }
        // Check the capability and permission just as before handoff, but do not record another intent or activate.
        if ((item.Capability.Block ?? permission.Check(item.Order)) is { } denied)
        {
            item.Refuse(denied);
            return;
        }
        item.Finish(new OrderCompleted(item.CorrelationId, Ready));
    }

    private static Task<OrderAnswer> Refusal(OrderRequest request, ErrorCode code) =>
        Task.FromResult<OrderAnswer>(new OrderFailed(request.CorrelationId, code));

    private static Task<OrderAnswer> Acknowledge(OrderRequest request) =>
        Task.FromResult<OrderAnswer>(new OrderCompleted(request.CorrelationId, Connecting));

    private static Task<OrderAnswer> Replay(OrderRequest request, Guid connectionId, QueuedOrder? item)
    {
        if (item is null || item.Order.ConnectionId != connectionId)
            return Refusal(request, ErrorCode.ResultNotAvailable);
        if (!item.Matches(request))
            return Refusal(request, ErrorCode.Conflict);
        if (item.Order.Capability == "connect" && !item.Completion.IsCompleted)
            return Acknowledge(request);
        return item.AnswerAsync(request.CorrelationId);
    }

    // Invoked only under gate. A timer, Abandon and handoff compete for this one removal.
    private bool Start(QueuedOrder item)
    {
        if (dispatch.Prepare(item, out var intent) is { } refusal)
        {
            if (refusal == ErrorCode.ResultNotAvailable)
                admitted[item.Order.OperationId] = null;
            // Low space can refuse this intent before the journal latches a defect.
            var block = refusal == ErrorCode.JournalUnwritable ? BlockScope.Session : Scope(dispatch.FindBlock());
            UpdateBlock(block);
            item.Refuse(refusal);
            return false;
        }
        active = item;
        var running = new RunningOrderView(item.Order.Capability, intent.IntentAt);
        var state = item.Order.Capability == "connect" ? SessionState.Connecting : SessionState.Busy;
        Update(snapshot with { State = state, Block = BlockScope.None, Stamp = clock.GetTimestamp(), View = snapshot.View with { Running = running } });
        // Reserve before releasing gate. No platform code or publication holds gate.
        _ = Task.Run(() => ExecuteAsync(item, intent));
        return true;
    }

    private async Task ExecuteAsync(QueuedOrder item, JournalEntry intent)
    {
        var result = await dispatch.RunAsync(item, intent, StopAdmission).ConfigureAwait(false);
        lock (gate)
        {
            active = null;
            var completion = new DetachedOrderView(item.Order.Capability, result.Error, clock.GetUtcNow());
            item.Outcome = completion;
            bool detached = abandoned.Contains(item.Order.ConnectionId);
            var view = snapshot.View with { Running = null };
            if (detached)
                view = Remember(view, completion);
            var next = result.Blocked ? SessionState.ReconciliationRequired : SettledState(item, result);
            var block = result.Blocked ? BlockScope.Session : BlockScope.None;
            if (result.Blocked)
                Drain();
            Update(snapshot with { State = next, Block = block, Stamp = clock.GetTimestamp(), View = view });
            item.Finish(detached ? new OrderFailed(item.CorrelationId, ErrorCode.ResultNotAvailable) : result.Answer);
            StartNext();
            RefreshView();
        }
    }

    private void StopAdmission()
    {
        lock (gate)
        {
            Drain();
            Update(snapshot with { State = SessionState.ReconciliationRequired, Block = BlockScope.Session, Stamp = clock.GetTimestamp() });
        }
    }

    private static SessionState SettledState(QueuedOrder item, DispatchResult result) =>
        item.Order.Capability == "connect" && result.Error is not null ? SessionState.Disconnected : SessionState.Ready;

    private void StartNext()
    {
        while (waiting.First is { } node)
        {
            var item = Remove(node);
            if (clock.GetElapsedTime(item.AcceptedStamp) >= WaitLimit)
                item.Refuse(ErrorCode.ExpiredBeforeDispatch);
            else if (Start(item))
                return;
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
