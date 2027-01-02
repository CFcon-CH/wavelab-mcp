using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class ConnectionToolsTests
{
    [Theory]
    [InlineData("running", "wave_lab_already_running")]
    [InlineData("helper", "wave_lab_already_running")]
    [InlineData("both", "wave_lab_already_running")]
    [InlineData("partial", "process_list_incomplete")]
    [InlineData("unreadable", "process_list_incomplete")]
    public async Task UnsafeStartIsRefusedWithoutBlockingTheNextAttempt(string surroundings, string reason)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default));
        var processes = Processes();
        if (surroundings is "running" or "both")
            processes[OtherPid] = "wavelab13";
        if (surroundings == "helper")
            processes[OtherPid] = "WaveLab Startup";
        if (surroundings == "both")
            processes[OtherPid + 1] = SurroundingsCheck.BridgeProcess;
        if (surroundings == "partial")
            processes.Remove(Environment.ProcessId);
        bool retry = false;
        var host = StartWith(fixture, platform, () =>
        {
            if (!retry)
            {
                fixture.Clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
                if (surroundings == "unreadable")
                    throw new InvalidOperationException("Synthetic census failure");
            }
            return processes;
        });
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            if (surroundings != "unreadable")
                Assert.Equal(ErrorCode.StartForbidden, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(false))));
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read().Queue.Running is null);
            Assert.Equal(0, platform.Activations);
            var snapshot = host.Read();
            Assert.Equal(SessionState.Disconnected, snapshot.Status.State);
            Assert.Equal(BlockScope.None, snapshot.Status.Block);
            Assert.Empty(snapshot.Open);
            Assert.Equal(reason, ErrorCatalog.Get(Assert.IsType<LastFailure>(snapshot.LastFailure).Code).WireName);
            var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            Assert.Null(report.SessionBlock);
            Assert.Null(Assert.Single(report.Capabilities, item => item.Name == CapabilityName.Connect).Block);
            Assert.Equal(reason, ReadWire(report).GetProperty("refusal_reason").GetString());

            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(ErrorCode.StartForbidden, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(false))));
            Assert.Equal(ErrorCode.StartForbidden, host.Read().LastFailure?.Code);

            retry = true;
            processes = Processes();
            processes[OtherPid] = SurroundingsCheck.BridgeProcess;
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read().Status.State == SessionState.Ready);
            var ready = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            Assert.False(ReadWire(ready).TryGetProperty("refusal_reason", out _));
            Assert.Equal(1, platform.Activations);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData("already_two", 0)]
    [InlineData("helper_near_match", 0)]
    [InlineData("other_version", 0)]
    [InlineData("second_during_readiness", 1)]
    public async Task AmbiguousCensusAfterActivationLeavesTheSessionBlocked(string scenario, int checks)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default));
        var host = StartWith(fixture, platform, () =>
        {
            var processes = Processes();
            if (platform.Activations > 0)
            {
                processes[OtherPid] = scenario == "other_version" ? "WaveLab12" : "WaveLab13";
                if (scenario == "already_two")
                    processes[OtherPid + 1] = "WaveLab13";
                if (scenario == "helper_near_match")
                    processes[OtherPid + 1] = "WaveLab Startup Extra";
                if (platform.Checks > 0)
                    processes[OtherPid + 1] = "WaveLab12";
            }
            return processes;
        });
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read().Queue.Running is null);
            Assert.Equal(SessionState.ReconciliationRequired, host.Read().Status.State);
            Assert.Equal(BlockScope.Session, host.Read().Status.Block);
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(host.Read().Open).Error);
            Assert.Equal(ErrorCode.PredecessorUnresolved, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(true))));
            Assert.Equal(1, platform.Activations);
            Assert.Equal(checks, platform.Checks);
            var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            var blocked = Assert.Single(report.Capabilities, item => item.Name == CapabilityName.Connect);
            Assert.Equal(ErrorCode.VerificationFailed, Assert.IsType<BlockFinding>(blocked.Block).Reason);
            var proof = ReadWire(report).GetProperty("start_proof");
            Assert.Equal(1, proof.GetProperty("attempt").GetInt32());
            Assert.Equal(0, proof.GetProperty("elapsed_ms").GetInt64());
            Assert.Equal("census", proof.GetProperty("failure").GetProperty("step").GetString());
            Assert.Equal("conflict", proof.GetProperty("failure").GetProperty("status").GetString());
            Assert.DoesNotContain("WaveLab12", proof.GetRawText(), StringComparison.Ordinal);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    private static JsonElement ReadWire(DiagnosticsReport report)
    {
        Assert.True(BridgeMessageCodec.TryEncode(report, out var payload));
        using var json = JsonDocument.Parse(payload);
        return json.RootElement.GetProperty("readiness").Clone();
    }

    private static int OtherPid => Environment.ProcessId + 1;

    private static Dictionary<int, string> Processes() => new() { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess };

    private static BridgeHost StartWith(HostFixture fixture, Platform platform, Func<IReadOnlyDictionary<int, string>> readProcesses) =>
        new(ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry(), ReadProcesses = readProcesses },
            null, platform, () => new Version(1, 2)));

    [Theory]
    [InlineData("connect", "[]", ErrorCode.InvalidArguments)]
    [InlineData("connect", "{\"other\":true}", ErrorCode.InvalidArguments)]
    [InlineData("connect", "{\"allow_start\":\"true\"}", ErrorCode.InvalidArguments)]
    [InlineData("connect", "{\"allow_start\":true}", ErrorCode.ProfileMismatch)]
    [InlineData("check_ready", "{}", ErrorCode.NotDispatched)]
    public void AdmissionOnlyInspectsCachedPolicyAndTheShapeOfTheRequest(string capability, string json, ErrorCode expected)
    {
        using var fixture = new HostFixture();
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            null, () => throw new InvalidOperationException("Not an admission operation"));
        using var arguments = JsonDocument.Parse(json);
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, capability, EffectClass.None, arguments.RootElement);
        Assert.Equal(expected, parts.Permission.Check(order));
        Assert.False(parts.Permits!(CapabilityName.Connect));
    }

    [Fact]
    public async Task StartupHelperDoesNotPreventReadinessAfterActivation()
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default));
        var host = StartWith(fixture, platform, () =>
        {
            var processes = Processes();
            if (platform.Activations != 0)
            {
                processes[OtherPid] = "WaveLab13";
                processes[OtherPid + 1] = "WaveLab Startup";
            }
            return processes;
        });
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read().Queue.Running is null);
            Assert.Equal(SessionState.Ready, host.Read().Status.State);
            Assert.Equal(1, platform.Checks);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task StartPermissionAlsoAppliesToTheCachedReadyAnswer()
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default));
        int scans = 0;
        var host = StartWith(fixture, platform, () =>
        {
            scans++;
            var processes = Processes();
            if (platform.Activations != 0)
                processes[OtherPid] = "WaveLab13";
            return processes;
        });
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal(ErrorCode.StartForbidden, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(false))));
            Assert.Equal(ErrorCode.InvalidArguments, HostFixture.CodeOf(await fixture.OrderAsync(connection, "connect")));
            Assert.Equal(0, platform.Activations);
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read().Status.State == SessionState.Ready);
            int readyScans = scans;
            Assert.Equal(ErrorCode.StartForbidden, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(false))));
            Assert.Equal("ready", State(await fixture.SendAsync(connection, Request(true))));
            Assert.Equal(1, platform.Activations);
            Assert.Equal(1, platform.Checks);
            Assert.Equal(readyScans, scans);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData(PlatformErrors.ClassNotRegistered, ErrorCode.OutcomeUnknown)]
    [InlineData(PlatformErrors.AccessDenied, ErrorCode.AccessDenied)]
    [InlineData(PlatformErrors.Success, ErrorCode.OutcomeUnknown)]
    public async Task ActivationFailureDoesNotCloseTheIntentAsHarmless(int result, ErrorCode reason)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        // Even without an earlier effect, the failed activation itself could have started a process.
        var platform = new Platform(new(result, false, new(CallStage.Activation, CallPosition.First, false, true)));
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            platform, () => throw new InvalidOperationException("No reached process"));
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read() is { Status.State: SessionState.ReconciliationRequired, Queue.Running: null });
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(host.Read().Open).Error);
            var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            Assert.True(Assert.Single(report.Capabilities, item => item.Name == CapabilityName.CheckReady).Released);
            var connect = Assert.Single(report.Capabilities, item => item.Name == CapabilityName.Connect);
            Assert.False(connect.Released);
            Assert.Equal(reason, Assert.IsType<BlockFinding>(connect.Block).Reason);
            Assert.Null(report.Readiness!.WaveLabVersion);
            AssertStage(report.Readiness, "activation", result == PlatformErrors.Success ? null : result);
            Assert.Equal(ErrorCode.PredecessorUnresolved, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(true))));
            Assert.Equal(1, platform.Activations);
            Assert.Equal(0, platform.Checks);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData(true, "activation")]
    [InlineData(false, "readiness")]
    public async Task AnOutstandingCallIsNamedAtTheStartDeadline(bool activating, string step)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var pending = new TaskCompletionSource<PlatformReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var platform = new Platform(new(PlatformErrors.Success, true, default))
        {
            PendingActivation = activating ? Suspend : null,
            PendingReadiness = activating ? null : Suspend,
        };
        Task<PlatformReply> Suspend()
        {
            entered.SetResult();
            return pending.Task;
        }
        var clock = new WaveLabReadinessTests.PollClock();
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry(), Clock = clock },
            null, platform, () => null);
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await entered.Task.WaitAsync(HostFixture.Limit);
            clock.ExpireStart();
            await HostFixture.UntilAsync(() => host.Read().Queue.Running is null);
            Assert.False(pending.Task.IsCompleted);
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(host.Read().Open).Error);
            var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            var proof = AssertStage(report.Readiness, step, null);
            Assert.Equal(1, proof.Attempt);
            Assert.Equal((long)DeadlineTable.Get(DeadlineKind.TotalStart).Limit.TotalMilliseconds, proof.ElapsedMs);
        }
        finally
        {
            pending.TrySetResult(new(PlatformErrors.Success, true, default));
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    private static StartProofFinding AssertStage(ReadinessFinding? readiness, string step, int? hResult)
    {
        var proof = Assert.IsType<StartProofFinding>(readiness?.StartProof);
        Assert.Equal(step, proof.Failure.Step.ToString(), ignoreCase: true);
        Assert.Equal(StartProofStatus.Unavailable, proof.Failure.Status);
        Assert.Equal(hResult, proof.Failure.HResult);
        return proof;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoReadinessOrAProofAtTheDeadlineCannotCloseTheIntent(bool lateProof)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        int proofChecks = 0;
        var platform = new Platform(new(PlatformErrors.Success, true, default), () =>
        {
            if (!lateProof)
                fixture.Clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
            return new PlatformReply(PlatformErrors.Success, lateProof, default);
        });
        Version Verify()
        {
            proofChecks++;
            fixture.Clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
            return new Version(1, 2);
        }
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            platform, Verify);
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.False(parts.Permits!(CapabilityName.MontageOverview));
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read() is { Status.State: SessionState.ReconciliationRequired, Queue.Running: null });
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(host.Read().Open).Error);
            Assert.Equal(1, platform.Checks);
            Assert.Equal(lateProof ? 1 : 0, proofChecks);
            Assert.Null(parts.ReadReadiness!()!.WaveLabVersion);
            AssertStage(parts.ReadReadiness!(), "readiness", null);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData(true, ErrorCode.OutcomeUnknown)]
    [InlineData(false, ErrorCode.OutcomeUnknown)]
    public async Task AReadinessExceptionOrMissingTargetProofCannotSettleAnActivation(bool readinessThrows, ErrorCode reason)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default), () => readinessThrows
            ? throw new InvalidOperationException("Synthetic readiness failure")
            : new PlatformReply(PlatformErrors.Success, true, default));
        var clock = new WaveLabReadinessTests.PollClock();
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry(), Clock = clock }, null, platform, () => null);
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            if (!readinessThrows)
            {
                await clock.PollScheduled.Task.WaitAsync(HostFixture.Limit);
                clock.Advance(TimeSpan.FromMilliseconds(250));
                await clock.SecondPollScheduled.Task.WaitAsync(HostFixture.Limit);
                clock.ExpireStart();
            }
            await HostFixture.UntilAsync(() => host.Read().Queue.Running is null);
            Assert.Equal(SessionState.ReconciliationRequired, host.Read().Status.State);
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(host.Read().Open).Error);
            var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            var connect = Assert.Single(report.Capabilities, item => item.Name == CapabilityName.Connect);
            Assert.Equal(reason, Assert.IsType<BlockFinding>(connect.Block).Reason);
            Assert.Equal(1, platform.Activations);
            if (readinessThrows)
            {
                Assert.Equal(1, platform.Checks);
                AssertStage(report.Readiness, "readiness", null);
            }
            else
            {
                Assert.Equal(2, platform.Checks);
                Assert.Equal(StartProofStep.Version, report.Readiness!.StartProof!.Failure.Step);
            }
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task ReadyWithUnreadableProofCanRecoverWithoutAnotherActivation()
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default));
        int attempts = 0;
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() },
            null, platform, () => Interlocked.Increment(ref attempts) == 1 ? null : new Version(13, 0));
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            // Drive the virtual polling timer until the queue settles.
            await HostFixture.UntilAsync(() =>
            {
                fixture.Clock.Advance(TimeSpan.FromMilliseconds(250));
                return host.Read().Queue.Running is null;
            });
            Assert.Equal(SessionState.Ready, host.Read().Status.State);
            Assert.Equal(1, platform.Activations);
            Assert.Equal(2, platform.Checks);
            Assert.Equal(2, attempts);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    private static string? State(BridgeMessage message) => Assert.IsType<OrderCompleted>(message).Data.GetProperty("state").GetString();

    private static OrderRequest Request(bool allowed) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "connect", JsonSerializer.SerializeToElement(new { allow_start = allowed }));

    private sealed class Platform(PlatformReply activation, Func<PlatformReply>? ready = null) : IPlatformAccess
    {
        public int Activations { get; private set; }
        public int Checks { get; private set; }
        public Func<Task<PlatformReply>>? PendingActivation { get; init; }
        public Func<Task<PlatformReply>>? PendingReadiness { get; init; }

        public Task<PlatformReply> ActivateAsync()
        {
            Activations++;
            return PendingActivation?.Invoke() ?? Task.FromResult(activation);
        }

        public Task<PlatformReply> CheckReadyAsync()
        {
            Checks++;
            return PendingReadiness?.Invoke() ?? Task.FromResult(ready?.Invoke() ?? new PlatformReply(PlatformErrors.Success, true, default));
        }

        public Task<PlatformReply> ExecuteAsync(Order order) => throw new NotSupportedException();
    }
}