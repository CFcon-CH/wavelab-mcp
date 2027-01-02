using System.Text.Json;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>One connection attempt, journalled by the queue.</summary>
public static class ConnectionTools
{
    /// <param name="platform">The STA binding for an approved profile; null in the offline product.</param>
    /// <param name="verifyProcess">Checks cached evidence of the instance reached by that binding, never the registered version alone.</param>
    public static HostParts Register(HostParts parts, ErrorCode? profileBlock, IPlatformAccess? platform, Func<Version?> verifyProcess)
        => Register(parts, profileBlock, platform, verifyProcess, null);

    /// <summary>The factory creates one fresh host and a verifier bound to that host, once per approved start.</summary>
    public static HostParts RegisterLifecycle(HostParts parts, ErrorCode? profileBlock,
        Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify)>? factory)
    {
        var lifetime = profileBlock is null && factory is not null ? new WaveLabLifetime(parts.Clock, factory) : null;
        return Register(parts, lifetime is null ? profileBlock ?? ErrorCode.ProfileMismatch : null, null, () => null, lifetime);
    }

    private static HostParts Register(HostParts parts, ErrorCode? profileBlock, IPlatformAccess? platform, Func<Version?> verifyProcess,
        WaveLabLifetime? lifetime)
    {
        var connect = new Connect(parts.Clock, profileBlock, platform, verifyProcess, new SurroundingsCheck(parts.ReadProcesses), lifetime);
        parts.Capabilities.Register(connect);
        return parts with { Permission = connect, Permits = connect.Permits, ReadReadiness = connect.Read, WaveLab = lifetime };
    }

    private sealed class Connect(TimeProvider clock, ErrorCode? profileBlock, IPlatformAccess? platform, Func<Version?> verifyProcess,
        SurroundingsCheck surroundings, WaveLabLifetime? lifetime) : ICapability, IDispatchPermission
    {
        private static readonly TimeSpan Limit = DeadlineTable.Get(DeadlineKind.TotalStart).Limit;
        private static readonly TimeSpan ReadyInterval = TimeSpan.FromMilliseconds(250);
        private static readonly JsonElement Ready = JsonSerializer.SerializeToElement(new { state = "ready" });
        private Observation observation = new(new(SessionState.Disconnected, clock.GetUtcNow(), null), profileBlock);

        public string Name => "connect";
        public EffectClass Effect => EffectClass.None;
        public ErrorCode? Block => Volatile.Read(ref observation).Error;
        private bool HasProfile => profileBlock is null && (platform is not null || lifetime is not null);
        public bool Permits(CapabilityName name) => HasProfile && name is CapabilityName.Connect or CapabilityName.CheckReady;

        public ReadinessFinding Read()
        {
            var finding = Volatile.Read(ref observation).Finding;
            return lifetime?.Read(finding) ?? finding;
        }

        // Called under the queue lock: bounded JSON inspection and in-memory decisions only.
        public ErrorCode? Check(Order order)
        {
            if (order.Capability != Name)
                return ErrorCode.NotDispatched;
            JsonElement args = order.Arguments;
            if (args.ValueKind != JsonValueKind.Object || args.GetPropertyCount() != 1 || !args.TryGetProperty("allow_start", out JsonElement start))
                return ErrorCode.InvalidArguments;
            return start.ValueKind switch
            {
                JsonValueKind.True => HasProfile ? null : profileBlock ?? ErrorCode.ProfileMismatch,
                JsonValueKind.False => ErrorCode.StartForbidden,
                _ => ErrorCode.InvalidArguments,
            };
        }

        public async Task<OrderAnswer> ExecuteAsync(Order order)
        {
            Publish(SessionState.Connecting, null, null);
            // Only the queue can reserve this start, after any prior host was retired.
            if (StartRefusal() is { } reason)
                return RefuseBeforeStart(order, reason);
            Version? version;
            ErrorCode? error;
            try
            {
                using var deadline = new CancellationTokenSource(Limit, clock);
                long started = clock.GetTimestamp();
                (version, error) = await ReachAsync(deadline.Token).ConfigureAwait(false);
                if (clock.GetElapsedTime(started) >= Limit)
                    (version, error) = (null, ErrorCode.OutcomeUnknown);
            }
            catch (Exception)
            {
                // A failed observation, including a deadline with an outstanding COM call, is not proof of no start.
                (version, error) = (null, ErrorCode.OutcomeUnknown);
            }
            if (error is { } failure)
            {
                if (failure is ErrorCode.NotDispatched or ErrorCode.ProcessListIncomplete or ErrorCode.WaveLabAlreadyRunning)
                    return RefuseBeforeStart(order, failure);
                Publish(SessionState.ReconciliationRequired, null, failure);
                return new OrderFailed(order.RequestId, failure);
            }
            // The replaceable host derives readiness from its retained process proof.
            if (lifetime is null)
                Publish(SessionState.Ready, version, error: null);
            return new OrderCompleted(order.RequestId, Ready);
        }

        private ErrorCode? StartRefusal() => surroundings.Observe().WaveLabCount switch
        {
            null => ErrorCode.ProcessListIncomplete,
            > 0 => ErrorCode.WaveLabAlreadyRunning,
            _ => null,
        };

        private OrderFailed RefuseBeforeStart(Order order, ErrorCode reason)
        {
            Publish(SessionState.Disconnected, null, null, reason);
            return new(order.RequestId, reason);
        }

        private async Task<(Version?, ErrorCode?)> ReachAsync(CancellationToken deadline)
        {
            WaveLabBinding? binding = null;
            if (lifetime is not null)
            {
                if (!lifetime.TryCreate(out var opening))
                    return (null, ErrorCode.NotDispatched);
                binding = await opening.WaitAsync(deadline).ConfigureAwait(false);
                deadline.ThrowIfCancellationRequested();
                // The factory must not activate. Recheck the census if constructing the STA took time.
                if (StartRefusal() is { } reason)
                    return (null, await lifetime.DiscardUnusedAsync(binding).ConfigureAwait(false) ? reason : ErrorCode.NotDispatched);
                if (!lifetime.MayActivate(binding))
                {
                    await lifetime.DiscardUnusedAsync(binding).ConfigureAwait(false);
                    return (null, ErrorCode.NotDispatched);
                }
            }
            IPlatformAccess target = (IPlatformAccess?)binding?.Host ?? platform!;
            PlatformReply activation = await target.ActivateAsync().WaitAsync(deadline).ConfigureAwait(false);
            if (activation.Error is { } failure)
                return (null, failure == ErrorCode.AccessDenied ? failure : ErrorCode.OutcomeUnknown);
            if (!activation.Value)
                return (null, ErrorCode.OutcomeUnknown);
            deadline.ThrowIfCancellationRequested();
            if (await WaitForReadyAsync(target, binding, deadline).ConfigureAwait(false) is { } readinessError)
                return (null, readinessError);
            deadline.ThrowIfCancellationRequested();
            if (binding is not null)
                return binding.Verify() is { } proof && lifetime!.Attach(binding, proof)
                    ? (proof.Version, null) : (null, ErrorCode.VerificationFailed);
            return verifyProcess() is { } version ? (version, null) : (null, ErrorCode.VerificationFailed);
        }

        // The name census detects ambiguity; only the host's proof can identify the COM target.
        private int? ReadActivatedProcessCount() => surroundings.Observe(afterActivation: true).WaveLabCount;

        private async Task<ErrorCode?> WaitForReadyAsync(IPlatformAccess target, WaveLabBinding? binding, CancellationToken deadline)
        {
            while (true)
            {
                deadline.ThrowIfCancellationRequested();
                int? before = ReadActivatedProcessCount();
                if (before is > 1)
                    return ErrorCode.VerificationFailed;
                if (binding is { } current && !lifetime!.MayCheckReady(current))
                    return ErrorCode.OutcomeUnknown;
                deadline.ThrowIfCancellationRequested();
                if (before.HasValue)
                {
                    var reply = await target.CheckReadyAsync().WaitAsync(deadline).ConfigureAwait(false);
                    if (reply.Error is not null)
                        return ErrorCode.OutcomeUnknown;
                    if (reply.Value)
                    {
                        deadline.ThrowIfCancellationRequested();
                        int? after = ReadActivatedProcessCount();
                        if (after is > 1)
                            return ErrorCode.VerificationFailed;
                        if (after.HasValue)
                            return null;
                    }
                }
                await Task.Delay(ReadyInterval, clock, deadline).ConfigureAwait(false);
            }
        }

        private void Publish(SessionState state, Version? version, ErrorCode? error, ErrorCode? refusal = null) =>
            Volatile.Write(ref observation, new Observation(new(state, clock.GetUtcNow(), version) { RefusalReason = refusal }, error));
        private sealed record Observation(ReadinessFinding Finding, ErrorCode? Error);
    }
}
