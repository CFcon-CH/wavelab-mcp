using System.Runtime.CompilerServices;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.ComHost;

public sealed partial class StaComHost
{
    private readonly Func<Guid, nint>? readFactory;
    private readonly ConditionalWeakTable<Order, BoundRead> carrierReads = new();

    /// <summary>Binds trusted Bridge input once to this exact order instance, never to its client arguments.</summary>
    public void BindCarrierRead(Order order, CarrierReadInput input)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposeRequested, this);
            if (carrierReads.TryGetValue(order, out _))
                throw new InvalidOperationException("Carrier input was already bound to this order.");
            carrierReads.Add(order, new BoundRead(input));
        }
    }

    public Task<PlatformReply> ExecuteAsync(Order order)
    {
        if (readFactory is null)
            return Task.FromResult(NotSent);

        lock (sync)
        {
            if (stopping)
                return Task.FromResult(NotSent);
            if (!carrierReads.TryGetValue(order, out var binding) || binding.Input is not { } read)
                return Task.FromResult(NotSent);
            binding.Input = null; // Consume even on refusal. The weak key prevents rebinding without retaining the order.
            if (!opened || active is not null)
                return Task.FromResult(NotSent);
            return Enqueue(new Work(CallStage.Invocation, clock.GetTimestamp(), read));
        }
    }

    private PlatformReply InvokeCarrierRead(Work work, CarrierReadInput read)
    {
        if (session is not DispatchComSession dispatch || dispatch.CarrierProcess is not { } held)
            return NotSent;

        try
        {
            return new CarrierReadSequence(dispatch, held, readFactory!, effect => CheckReadStep(work, effect)).Run(read)
                ? new(PlatformErrors.Success, true, default)
                : Unknown;
        }
        catch (Exception)
        {
            return InterruptedReply(work);
        }
    }

    private void CheckReadStep(Work work, bool mayHaveEffect)
    {
        lock (sync)
        {
            if (stopping || Expired(work))
                throw new OperationCanceledException("Carrier read admission closed.");
            // Commit before calling the vtable, without holding the lock across COM.
            work.EffectStarted = work.EffectStarted || mayHaveEffect;
        }
    }

    private static PlatformReply InterruptedReply(Work work) =>
        work.Read is not null && !work.EffectStarted ? NotSent : Unknown;

    // Caller holds sync. A timer arriving immediately waits until the work is visible.
    private Task<PlatformReply> Enqueue(Work work)
    {
        work.Timer = clock.CreateTimer(Expire, work, deadline, Timeout.InfiniteTimeSpan);
        active = work;
        wake.Set();
        return work.Reply.Task;
    }

    private sealed class BoundRead(CarrierReadInput input)
    {
        public CarrierReadInput? Input { get; set; } = input;
    }

    private sealed class Work(CallStage stage, long started, CarrierReadInput? read = null)
    {
        public CallStage Stage { get; } = stage;
        public long Started { get; } = started;
        public CarrierReadInput? Read { get; } = read;
        public bool EffectStarted { get; set; }
        public TaskCompletionSource<PlatformReply> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ITimer Timer { get; set; } = null!;
    }
}
