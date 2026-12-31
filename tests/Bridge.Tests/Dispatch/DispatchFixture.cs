using System.Collections.Concurrent;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Dispatch;

internal sealed class DispatchFixture : ICapabilityRegistry, IJournal, IDispatchPermission
{
    public readonly ManualClock Clock = new();
    public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly ConcurrentQueue<Order> Started = new();
    public readonly ConcurrentQueue<JournalEntry> Published = new();
    public readonly HashSet<Guid> Known = [];
    public ErrorCode? Block { get; set; }
    public ErrorCode? CapabilityBlock { get; set; }
    public EffectClass CapabilityEffect { get; set; }
    public EffectClass Allowed { get; set; } = EffectClass.None;
    public long Generation { get; set; } = 1;
    public bool HasSpace { get; set; } = true;
    public int Intents { get; private set; }
    public int Writes { get; private set; }
    public Func<JournalEntry, ErrorCode?>? Publication { get; set; }
    public Func<Order, Task<OrderAnswer>>? Execution { get; set; }
    public IReadOnlyCollection<ICapability> All => [new Capability(this, "read"), new Capability(this, "connect")];
    public ICapability? Find(string name) => All.SingleOrDefault(entry => entry.Name == name);
    public void Register(ICapability capability) => throw new NotSupportedException();
    public ErrorCode? FindBlock() => Block;
    public IReadOnlyList<JournalEntry> ReadOpen() => throw new InvalidOperationException("Dispatch must not read order details.");
    public ErrorCode? RecordProcess(Guid requestId, ProcessIdentity process) => throw new NotSupportedException();

    public OrderQueue Create(SessionState state = SessionState.Ready, TimeProvider? clock = null) =>
        new(this, this, this, clock ?? Clock, state, Generation);
    public ErrorCode? Permission { get; set; }
    public ErrorCode? Check(Order order) => Permission;

    public ErrorCode? RecordIntent(JournalEntry entry)
    {
        Intents++;
        if (Block is not null)
            return Block;
        if (entry.Effect > Allowed)
            return ErrorCode.InstallationUnproven;
        if (entry.Generation != Generation)
            return ErrorCode.NotDispatched;
        if (Known.Contains(entry.OperationId))
            return ErrorCode.ResultNotAvailable;
        if (!HasSpace)
            return ErrorCode.JournalUnwritable;
        Known.Add(entry.OperationId);
        Writes++;
        return null;
    }

    public ErrorCode? Publish(JournalEntry entry)
    {
        var failure = Publication?.Invoke(entry);
        if (failure is null)
            Published.Enqueue(entry);
        if (failure is not null || !entry.Evidence.EffectProven)
            Block = ErrorCode.PredecessorUnresolved;
        return failure;
    }

    private sealed class Capability(DispatchFixture fixture, string name) : ICapability
    {
        public string Name => name;
        public EffectClass Effect => fixture.CapabilityEffect;
        public ErrorCode? Block => fixture.CapabilityBlock;

        public async Task<OrderAnswer> ExecuteAsync(Order order)
        {
            fixture.Started.Enqueue(order);
            fixture.Entered.TrySetResult();
            if (fixture.Execution is { } execute)
                return await execute(order);
            await fixture.Release.Task;
            return new OrderCompleted(order.RequestId, order.Arguments);
        }
    }
}
