using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Dispatch;

internal sealed class QueuedOrder(OrderRequest request, Order order, ICapability capability, DateTimeOffset acceptedAt, long acceptedStamp)
{
    // Null means the publication cannot be named on the wire; the transport closes only this connection.
    private readonly TaskCompletionSource<OrderAnswer?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Order Order { get; } = order;
    public ICapability Capability { get; } = capability;
    public DateTimeOffset AcceptedAt { get; } = acceptedAt;
    public long AcceptedStamp { get; } = acceptedStamp;
    public Guid CorrelationId { get; } = request.CorrelationId;
    public ITimer? Timer { get; set; }
    public long WaveLabEpoch { get; set; }
    public DetachedOrderView? Outcome { get; set; }
    public Task<OrderAnswer?> Completion => completion.Task;

    public bool Matches(OrderRequest retry) => Order.Capability == retry.Capability && JsonElement.DeepEquals(Order.Arguments, retry.Arguments);

    public void Finish(OrderAnswer? answer) => completion.SetResult(answer);

    public void Refuse(ErrorCode error) => Finish(new OrderFailed(CorrelationId, error));

    public async Task<OrderAnswer> AnswerAsync(Guid correlationId)
    {
        var answer = await Completion.ConfigureAwait(false);
        return answer switch
        {
            OrderCompleted result => new OrderCompleted(correlationId, result.Data),
            OrderFailed failure => new OrderFailed(correlationId, failure.Code),
            _ => throw new IOException("The journal cannot attest to the published outcome."),
        };
    }
}
