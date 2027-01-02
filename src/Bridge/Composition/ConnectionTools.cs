using System.Text.Json;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>One connection attempt, journalled by the queue. Diagnostics only reads its last observation.</summary>
public static class ConnectionTools
{
    /// <param name="platform">The STA binding for an approved profile; null in the offline product.</param>
    /// <param name="verifyProcess">Checks cached evidence of the instance reached by that binding, never the registered version alone.</param>
    public static HostParts Register(HostParts parts, ErrorCode? profileBlock, IPlatformAccess? platform, Func<Version?> verifyProcess)
    {
        var connect = new Connect(parts.Clock, profileBlock, platform, verifyProcess, new SurroundingsCheck(parts.ReadProcesses));
        parts.Capabilities.Register(connect);
        return parts with { Permission = connect, Permits = connect.Permits, ReadReadiness = connect.Read };
    }

    private sealed class Connect(TimeProvider clock, ErrorCode? profileBlock, IPlatformAccess? platform, Func<Version?> verifyProcess,
        SurroundingsCheck surroundings)
        : ICapability, IDispatchPermission
    {
        private static readonly TimeSpan Limit = DeadlineTable.Get(DeadlineKind.TotalStart).Limit;
        private static readonly JsonElement Ready = JsonSerializer.SerializeToElement(new { state = "ready" });
        private Observation observation = new(new(SessionState.Disconnected, clock.GetUtcNow(), null), profileBlock);

        public string Name => "connect";
        public EffectClass Effect => EffectClass.None;
        public ErrorCode? Block => Volatile.Read(ref observation).Error;

        public ReadinessFinding Read() => Volatile.Read(ref observation).Finding;

        public bool Permits(CapabilityName name) => profileBlock is null && platform is not null
            && name is CapabilityName.Connect or CapabilityName.CheckReady;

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
                JsonValueKind.True => platform is null ? ErrorCode.ProfileMismatch : null,
                JsonValueKind.False => ErrorCode.StartForbidden,
                _ => ErrorCode.InvalidArguments,
            };
        }

        public async Task<OrderAnswer> ExecuteAsync(Order order)
        {
            Publish(SessionState.Connecting, null, null);
            // The queue has handed off the order. No lock and no possible activation yet.
            ErrorCode? refusal = surroundings.Observe().WaveLabCount switch
            {
                null => ErrorCode.ProcessListIncomplete,
                > 0 => ErrorCode.WaveLabAlreadyRunning,
                _ => null,
            };
            if (refusal is { } reason)
            {
                Publish(SessionState.Disconnected, null, null, reason);
                return new OrderFailed(order.RequestId, reason);
            }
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
                Publish(SessionState.ReconciliationRequired, null, failure);
                return new OrderFailed(order.RequestId, failure);
            }
            Publish(SessionState.Ready, version, null);
            return new OrderCompleted(order.RequestId, Ready);
        }

        private async Task<(Version?, ErrorCode?)> ReachAsync(CancellationToken deadline)
        {
            PlatformReply activation = await platform!.ActivateAsync().WaitAsync(deadline).ConfigureAwait(false);
            if (activation.Error is { } failure)
                return (null, failure == ErrorCode.AccessDenied ? failure : ErrorCode.OutcomeUnknown);
            if (!activation.Value)
                return (null, ErrorCode.OutcomeUnknown);

            deadline.ThrowIfCancellationRequested();
            if (HasAmbiguousProcessCensus())
                return (null, ErrorCode.VerificationFailed);
            PlatformReply ready = await platform.CheckReadyAsync().WaitAsync(deadline).ConfigureAwait(false);
            if (ready.Error is not null || !ready.Value)
                return (null, ErrorCode.OutcomeUnknown);
            if (HasAmbiguousProcessCensus())
                return (null, ErrorCode.VerificationFailed);
            return verifyProcess() is { } version ? (version, null) : (null, ErrorCode.VerificationFailed);
        }

        // The name census detects ambiguity; only verifyProcess can prove the COM target.
        private bool HasAmbiguousProcessCensus() => surroundings.Observe().WaveLabCount is not (<= 1);

        private void Publish(SessionState state, Version? version, ErrorCode? error, ErrorCode? refusal = null) =>
            Volatile.Write(ref observation, new Observation(new(state, clock.GetUtcNow(), version) { RefusalReason = refusal }, error));

        private sealed record Observation(ReadinessFinding Finding, ErrorCode? Error);
    }
}