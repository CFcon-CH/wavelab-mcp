using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Dispatch;

/// <summary>One queue per Bridge. Only the active reservation can enter a capability.</summary>
public sealed partial class OrderQueue : IOrderQueue, IStatusSource
{
    private const int Capacity = 4;
    private static readonly TimeSpan WaitLimit = DeadlineTable.Get(DeadlineKind.QueueWait).Limit;
    private static readonly JsonElement Connecting = JsonSerializer.SerializeToElement(new { state = "connecting" });
    private static readonly JsonElement Ready = JsonSerializer.SerializeToElement(new { state = "ready" });
    private static readonly JsonElement ExplicitStart = JsonSerializer.SerializeToElement(new { allow_start = true });
    private readonly Lock gate;
    private readonly ICapabilityRegistry capabilities;
    private readonly IDispatchPermission permission;
    private readonly TimeProvider clock;
    private readonly OrderDispatch dispatch;
    private readonly WaveLabLifetime? waveLab;
    private readonly BridgeBuildInfo build = BridgeBuildInfo.Current;
    private readonly LinkedList<QueuedOrder> waiting = new();
    private readonly Dictionary<Guid, QueuedOrder?> admitted = [];
    private readonly HashSet<Guid> abandoned = [];
    private readonly Guid local = Guid.NewGuid();
    private Snapshot snapshot;
    private QueuedOrder? active;
    private bool closed;

    public OrderQueue(IJournal journal, ICapabilityRegistry capabilities, IDispatchPermission permission, TimeProvider clock,
        SessionState initialState, long generation) : this(journal, capabilities, permission, clock, initialState, generation, null) { }

    internal OrderQueue(IJournal journal, ICapabilityRegistry capabilities, IDispatchPermission permission, TimeProvider clock,
        SessionState initialState, long generation, WaveLabLifetime? waveLab)
    {
        this.capabilities = capabilities;
        this.permission = permission;
        this.clock = clock;
        this.waveLab = waveLab;
        gate = waveLab?.Gate ?? new Lock();
        dispatch = new OrderDispatch(journal, permission, clock);
        snapshot = new Snapshot(initialState, generation, Scope(dispatch.FindBlock()), clock.GetTimestamp(), new QueueView(Capacity, null, [], []));
    }

    public int Depth => ReadView().Waiting.Length;
    public QueueView ReadView() => Volatile.Read(ref snapshot).View;

    public SessionStatus Read() => Read(out _, out _);

    internal SessionStatus Read(out WaveLabOpening opening, out QueueView view)
    {
        if (waveLab is null)
        {
            opening = WaveLabOpening.Unavailable;
            return Describe(Volatile.Read(ref snapshot), out view);
        }
        lock (gate)
        {
            RefreshBinding();
            opening = Opening();
            return Describe(snapshot, out view);
        }
    }

    private SessionStatus Describe(Snapshot current, out QueueView view)
    {
        view = current.View;
        return new SessionStatus(current.State, clock.GetElapsedTime(current.Stamp), current.Generation, view.Waiting.Length, current.Block, build);
    }

    private WaveLabOpening Opening() => waveLab!.Opening(closed,
        active is not null || snapshot.State == SessionState.ReconciliationRequired ||
        (snapshot.Block == BlockScope.Session && dispatch.FindBlock() is not null));

    private void RefreshBinding()
    {
        if (waveLab is null)
            return;
        waveLab.Refresh();
        if (!closed && active is null)
            waveLab.RetireExited(snapshot.State == SessionState.ReconciliationRequired);
        if (snapshot.State is not (SessionState.Ready or SessionState.Busy) || waveLab.IsUsable)
            return;
        Drain();
        Update(snapshot with { State = SessionState.Disconnected, Stamp = clock.GetTimestamp() });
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

    internal async Task OpenWaveLabAsync()
    {
        if (waveLab is null)
            return;
        var request = new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "connect", ExplicitStart);
        try
        {
            await SubmitAsync(request, local, localStart: true).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // An unconfirmed publication is already shown as an open order on the snapshot.
        }
        finally
        {
            lock (gate)
                admitted.Remove(request.OperationId);
        }
    }

    public Task<OrderAnswer> SubmitAsync(OrderRequest request, Guid connectionId) => SubmitAsync(request, connectionId, localStart: false);

    private Task<OrderAnswer> SubmitAsync(OrderRequest request, Guid connectionId, bool localStart)
    {
        lock (gate)
        {
            RefreshBinding();
            if (admitted.TryGetValue(request.OperationId, out var prior))
                return Replay(request, connectionId, prior);
            if (closed || abandoned.Contains(connectionId))
                return Refusal(request, ErrorCode.NotDispatched);
            if (snapshot.State == SessionState.ReconciliationRequired)
                return Refusal(request, ErrorCode.PredecessorUnresolved);
            bool connect = request.Capability == "connect";
            if (waveLab is not null && connect && active is null && snapshot.Block == BlockScope.Session && dispatch.FindBlock() is { } block)
                return Refusal(request, block);
            if (!CanAccept(connect) || (localStart && Opening() is not (WaveLabOpening.CanOpen or WaveLabOpening.Closed)))
                return Refusal(request, ErrorCode.NotReady);
            if (!connect && waiting.Count == Capacity)
                return Refusal(request, ErrorCode.QueueFull);
            if (request.Arguments.ValueKind == JsonValueKind.Undefined || capabilities.Find(request.Capability) is not { } capability)
                return Refusal(request, ErrorCode.InvalidArguments);
            var order = new Order(Guid.NewGuid(), request.OperationId, connectionId, snapshot.Generation, capability.Name, capability.Effect,
                request.Arguments.Clone());
            var item = new QueuedOrder(request, order, capability, clock.GetUtcNow(), clock.GetTimestamp()) { WaveLabEpoch = waveLab?.Epoch ?? 0 };
            admitted.Add(order.OperationId, item);
            if (connect && snapshot.State != SessionState.Disconnected)
                CompleteConnect(item);
            else if (active is null)
            {
                if (Start(item) && connect && !localStart)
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

    private bool CanAccept(bool connect) => snapshot.State switch
    {
        SessionState.Ready or SessionState.Busy => true,
        SessionState.Disconnected => connect && active is null &&
            (waveLab is null || Opening() is WaveLabOpening.CanOpen or WaveLabOpening.Closed),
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
        if ((item.Capability.Block ?? permission.Check(item.Order)) is { } denied)
        {
            item.Refuse(denied);
            return;
        }
        if (waveLab is not null && !waveLab.Usable())
        {
            RefreshBinding();
            item.Refuse(ErrorCode.NotReady);
            return;
        }
        item.Finish(new OrderCompleted(item.CorrelationId, Ready));
    }

    private static Task<OrderAnswer> Refusal(OrderRequest request, ErrorCode code) =>
        Task.FromResult<OrderAnswer>(new OrderFailed(request.CorrelationId, code));

    private static Task<OrderAnswer> Acknowledge(OrderRequest request) =>
        Task.FromResult<OrderAnswer>(new OrderCompleted(request.CorrelationId, Connecting));

    private Task<OrderAnswer> Replay(OrderRequest request, Guid connectionId, QueuedOrder? item)
    {
        if (item is null || item.Order.ConnectionId != connectionId)
            return Refusal(request, ErrorCode.ResultNotAvailable);
        if (!item.Matches(request))
            return Refusal(request, ErrorCode.Conflict);
        bool starting = item.Order.Capability == "connect" && !item.Completion.IsCompleted;
        if (waveLab is not null && (item.WaveLabEpoch != waveLab.Epoch ||
            (!(item.Completion.IsCompletedSuccessfully && item.Completion.Result is OrderFailed) &&
                !(starting ? waveLab.CanReportStarting : waveLab.Usable()))))
            return Refusal(request, ErrorCode.ResultNotAvailable);
        return starting ? Acknowledge(request) : item.AnswerAsync(request.CorrelationId);
    }

    internal WaveLabQuit RequestQuit(bool force)
    {
        lock (gate)
        {
            var decision = waveLab?.Quit(force) ?? WaveLabQuit.Allowed;
            if (decision == WaveLabQuit.Allowed)
                Close();
            return decision;
        }
    }

    public Task CloseAsync()
    {
        lock (gate)
            Close();
        return Task.CompletedTask;
    }

    private void Close()
    {
        closed = true;
        waveLab?.Fence();
        Drain();
        RefreshView();
    }

    internal Task ReleaseWaveLabAsync() => waveLab?.StopAsync() ?? Task.CompletedTask;
}
