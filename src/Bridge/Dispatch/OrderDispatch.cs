using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Dispatch;

internal sealed class OrderDispatch(IJournal journal, IDispatchPermission permission, TimeProvider clock)
{
    public ErrorCode? FindBlock() => journal.FindBlock();

    public ErrorCode? Prepare(QueuedOrder item, out JournalEntry intent)
    {
        var order = item.Order;
        intent = new JournalEntry(order.RequestId, order.OperationId, order.Generation, order.Effect, clock.GetUtcNow(), default, null);
        return journal.FindBlock() ?? item.Capability.Block ?? permission.Check(order) ?? journal.RecordIntent(intent);
    }

    public async Task<DispatchResult> RunAsync(QueuedOrder item, JournalEntry intent, Action blockAdmission,
        Func<bool>? mayEnter = null, Func<bool>? mayPublishSuccess = null)
    {
        OrderAnswer answer;
        try
        {
            answer = mayEnter?.Invoke() == false
                ? new OrderFailed(item.CorrelationId, ErrorCode.NotDispatched)
                : await item.Capability.ExecuteAsync(item.Order).ConfigureAwait(false);
            if (answer is OrderCompleted && mayPublishSuccess?.Invoke() == false)
                answer = new OrderFailed(item.CorrelationId, ErrorCode.OutcomeUnknown);
        }
        catch (Exception)
        {
            // Once control entered the capability a thrown exception is not proof of non-execution.
            answer = new OrderFailed(item.CorrelationId, ErrorCode.OutcomeUnknown);
        }

        var error = (answer as OrderFailed)?.Code;
        bool proven = error is null || ErrorCatalog.Get(error.Value).Effect is OrderEffect.None or OrderEffect.Settled;
        if (!proven)
            blockAdmission();
        var finding = intent with { Evidence = new OrderEvidence(false, proven), Error = error };
        var publicationError = PublishOrUnknown(journal, finding);
        if (publicationError is null && proven)
            publicationError = PublishOrUnknown(journal, finding with { Evidence = new OrderEvidence(true, true) });

        return publicationError switch
        {
            ErrorCode.JournalUnwritable => new DispatchResult(null, ErrorCode.OutcomeUnknown, true),
            null => new DispatchResult(answer, error, !proven),
            _ => new DispatchResult(new OrderFailed(item.CorrelationId, ErrorCode.OutcomeUnknown), ErrorCode.OutcomeUnknown, true),
        };

        static ErrorCode? PublishOrUnknown(IJournal target, JournalEntry entry)
        {
            try
            {
                return target.Publish(entry);
            }
            catch (Exception)
            {
                // A thrown publication cannot prove the outcome and must not strand the active order.
                return ErrorCode.OutcomeUnknown;
            }
        }
    }
}

internal sealed record DispatchResult(OrderAnswer? Answer, ErrorCode? Error, bool Blocked);
