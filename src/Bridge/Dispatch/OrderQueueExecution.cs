using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Dispatch;

public sealed partial class OrderQueue
{
    // Invoked only under gate. A timer, Abandon and handoff compete for this one removal.
    private bool Start(QueuedOrder item)
    {
        bool connect = item.Order.Capability == "connect";
        if (closed || (waveLab is not null && (connect ? !CanAccept(connect) : !CanUseBinding(item))))
        {
            item.Refuse(ErrorCode.NotDispatched);
            return false;
        }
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
        if (connect && waveLab is not null)
        {
            waveLab.Begin();
            item.WaveLabEpoch = waveLab.Epoch;
        }
        active = item;
        var running = new RunningOrderView(item.Order.Capability, intent.IntentAt);
        var state = connect ? SessionState.Connecting : SessionState.Busy;
        Update(snapshot with { State = state, Block = BlockScope.None, Stamp = clock.GetTimestamp(), View = snapshot.View with { Running = running } });
        // Reserve before releasing gate. No COM call or journal outcome publication holds gate.
        _ = Task.Run(() => ExecuteAsync(item, intent, connect));
        return true;
    }

    private async Task ExecuteAsync(QueuedOrder item, JournalEntry intent, bool connect)
    {
        var result = await dispatch.RunAsync(item, intent, StopAdmission,
            waveLab is null ? null : () => MayEnter(item, connect),
            waveLab is null ? null : () => MayPublishSuccess(item, connect)).ConfigureAwait(false);
        lock (gate)
        {
            bool live = waveLab is null || IsLive(item, connect);
            if (!live && result.Answer is OrderCompleted)
            {
                // The journal may already have settled the effect; never expose Ready or a result tied to the old binding.
                result = result with { Answer = new OrderFailed(item.CorrelationId, ErrorCode.ResultNotAvailable), Error = ErrorCode.ResultNotAvailable };
            }
            active = null;
            var completion = new DetachedOrderView(item.Order.Capability, result.Error, clock.GetUtcNow());
            item.Outcome = completion;
            bool detached = abandoned.Contains(item.Order.ConnectionId);
            var view = snapshot.View with { Running = null };
            if (detached)
                view = Remember(view, completion);
            var next = result.Blocked ? SessionState.ReconciliationRequired
                : !live || (connect && result.Error is not null) ? SessionState.Disconnected : SessionState.Ready;
            if (connect)
                waveLab?.Settle(next);
            var block = result.Blocked ? BlockScope.Session : BlockScope.None;
            if (result.Blocked || !live)
                Drain();
            Update(snapshot with { State = next, Block = block, Stamp = clock.GetTimestamp(), View = view });
            item.Finish(detached ? new OrderFailed(item.CorrelationId, ErrorCode.ResultNotAvailable) : result.Answer);
            StartNext();
            RefreshView();
        }
    }

    private bool CanUseBinding(QueuedOrder item) => item.WaveLabEpoch == waveLab!.Epoch && waveLab.Usable();

    private bool MayEnter(QueuedOrder item, bool connect)
    {
        lock (gate)
            return !closed && ReferenceEquals(item, active) && (connect || CanUseBinding(item));
    }

    private bool MayPublishSuccess(QueuedOrder item, bool connect)
    {
        lock (gate)
            return ReferenceEquals(item, active) && IsLive(item, connect);
    }

    private bool IsLive(QueuedOrder item, bool connect) => !closed && (connect ? waveLab!.ConfirmCandidate() : CanUseBinding(item));

    private void StopAdmission()
    {
        lock (gate)
        {
            Drain();
            Update(snapshot with { State = SessionState.ReconciliationRequired, Block = BlockScope.Session, Stamp = clock.GetTimestamp() });
        }
    }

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
}
