using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Dispatch;

/// <summary>The host, its own verifier, and the independently retained process proof.</summary>
internal sealed class WaveLabBinding(IWaveLabHost host, Func<VerifiedWaveLab?> verify, Func<StartProofFailure?> readFailure)
{
    private VerifiedWaveLab? proof;
    private Task? release;
    private bool exited;

    private readonly ObservedHost observed = new(host);

    public IWaveLabHost Host => observed;
    public Func<VerifiedWaveLab?> Verify { get; } = verify;
    public Func<StartProofFailure?> ReadProofFailure { get; } = readFailure;
    public Version Version => proof!.Version;
    public bool HasProof => proof is not null;
    public bool ActivationCommitted { get; set; }

    /// <summary>The activation itself has returned. The end of the order is no proof: its deadline stops only the waiting.</summary>
    public bool ActivationReturned => observed.ActivationReturned;
    public bool Exited => exited;
    public void Attach(VerifiedWaveLab value) => proof = value;

    public WaveLabProcessState Read()
    {
        // Exit of a retained kernel object is irreversible. Never select another process by PID.
        if (exited)
            return WaveLabProcessState.Exited;
        try
        {
            var state = proof?.Process.Read() ?? WaveLabProcessState.Unknown;
            exited = state == WaveLabProcessState.Exited;
            return state;
        }
        catch (Exception)
        {
            return WaveLabProcessState.Unknown;
        }
    }

    /// <summary>Only without a proof, after <see cref="Composition.WaveLabAbsence"/> has established the end.</summary>
    public void MarkExited() => exited = true;

    public static void Drop(VerifiedWaveLab? value)
    {
        try { value?.Process.Dispose(); }
        catch (Exception) { /* Releasing a process handle does not establish STA termination. */ }
    }

    public void DropProof()
    {
        Drop(proof);
        proof = null;
    }

    // Invoked under the admission gate, but neither the release request nor COM cleanup runs there.
    public Task Release() => release ??= Task.Run(async () =>
    {
        Host.Dispose();
        await Host.Completion.ConfigureAwait(false);
    });

    /// <summary>Passes every call on and keeps whether the activation has returned, also after its caller stopped waiting.</summary>
    private sealed class ObservedHost(IWaveLabHost host) : IWaveLabHost
    {
        private bool activationReturned;

        public bool ActivationReturned => Volatile.Read(ref activationReturned);
        public Task Completion => host.Completion;

        public async Task<PlatformReply> ActivateAsync()
        {
            var reply = await host.ActivateAsync().ConfigureAwait(false);
            // A host that gives up waiting answers with an error that proves nothing, while its call may still run.
            // Only an error of the call itself names the activation as its stage.
            Volatile.Write(ref activationReturned, reply.Error is null || reply.Evidence.Stage == CallStage.Activation);
            return reply;
        }

        public Task<PlatformReply> CheckReadyAsync() => host.CheckReadyAsync();
        public Task<PlatformReply> ExecuteAsync(Order order) => host.ExecuteAsync(order);
        public void Dispose() => host.Dispose();
    }
}
