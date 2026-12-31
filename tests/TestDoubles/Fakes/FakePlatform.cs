using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.TestDoubles.Fakes;

public enum PlatformBehaviour
{
    Answer,
    AnswerLate,
    Refuse,
    Disconnect,
    Block,
}

/// <summary>Platform without WaveLab. Counts every call when it arrives, whether or not it ever returns.</summary>
public sealed class FakePlatform(TimeProvider clock) : IPlatformAccess
{
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int activations;
    private int readyChecks;
    private int executions;

    public PlatformBehaviour Behaviour { get; set; }

    /// <summary>How long <see cref="PlatformBehaviour.AnswerLate"/> takes on the injected clock.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>What a refusal can prove. Nothing, unless a test says otherwise.</summary>
    public PlatformCallEvidence RefusalEvidence { get; set; }

    public int Activations => Volatile.Read(ref activations);
    public int ReadyChecks => Volatile.Read(ref readyChecks);
    public int Executions => Volatile.Read(ref executions);
    public int Calls => Activations + ReadyChecks + Executions;

    /// <summary>Lets all blocked calls return.</summary>
    public void Release() => released.TrySetResult();

    public Task<PlatformReply> ActivateAsync() => Count(ref activations);

    public Task<PlatformReply> CheckReadyAsync() => Count(ref readyChecks);

    public Task<PlatformReply> ExecuteAsync(Order order) => Count(ref executions);

    private Task<PlatformReply> Count(ref int counter)
    {
        Interlocked.Increment(ref counter);
        return ReplyAsync();
    }

    private async Task<PlatformReply> ReplyAsync()
    {
        switch (Behaviour)
        {
            case PlatformBehaviour.Refuse:
                return new PlatformReply(PlatformErrors.CallRejected, false, RefusalEvidence);
            case PlatformBehaviour.Disconnect:
                return new PlatformReply(PlatformErrors.Disconnected, false, default);
            case PlatformBehaviour.Block:
                await released.Task;
                break;
            case PlatformBehaviour.AnswerLate:
                await Task.Delay(Delay, clock);
                break;
        }
        return new PlatformReply(PlatformErrors.Success, true, default);
    }
}
