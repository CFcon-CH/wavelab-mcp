using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Profile;
using WaveLab.Mcp.Windows.Tests.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed partial class DispatchProcessTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData("matching", null)]
    [InlineData("absent", ErrorCode.OutcomeUnknown)]
    [InlineData("ambiguous", ErrorCode.VerificationFailed)]
    [InlineData("wrong-path", ErrorCode.VerificationFailed)]
    [InlineData("foreign", ErrorCode.VerificationFailed)]
    [InlineData("exited", ErrorCode.VerificationFailed)]
    [InlineData("replacement", ErrorCode.VerificationFailed)]
    [InlineData("reused-pid", ErrorCode.VerificationFailed)]
    [InlineData("zero-pid", ErrorCode.OutcomeUnknown)]
    [InlineData("zero-hint", ErrorCode.OutcomeUnknown)]
    [InlineData("large-pid", ErrorCode.OutcomeUnknown)]
    [InlineData("wrong-then-correct", ErrorCode.VerificationFailed)]
    [InlineData("wrong-version", ErrorCode.VerificationFailed)]
    [InlineData("low-with-point", null)]
    [InlineData("high", null)]
    [InlineData("high-sta", null)]
    [InlineData("high-missing-hint", ErrorCode.VerificationFailed)]
    [InlineData("high-no-container", ErrorCode.OutcomeUnknown)]
    [InlineData("high-missing-point", ErrorCode.OutcomeUnknown)]
    [InlineData("high-foreign", ErrorCode.VerificationFailed)]
    [InlineData("high-silent", ErrorCode.OutcomeUnknown)]
    [InlineData("high-success", ErrorCode.OutcomeUnknown)]
    [InlineData("high-replaced", ErrorCode.VerificationFailed)]
    [InlineData("before-denied", ErrorCode.OutcomeUnknown)]
    [InlineData("sample-com", ErrorCode.OutcomeUnknown)]
    [InlineData("after-denied", ErrorCode.OutcomeUnknown)]
    [InlineData("marshal-denied", ErrorCode.OutcomeUnknown)]
    [InlineData("short-objref", ErrorCode.OutcomeUnknown)]
    [InlineData("wrong-signature", ErrorCode.OutcomeUnknown)]
    [InlineData("wrong-kind", ErrorCode.OutcomeUnknown)]
    [InlineData("wrong-iid", ErrorCode.OutcomeUnknown)]
    [InlineData("false", ErrorCode.OutcomeUnknown)]
    [InlineData("integer", ErrorCode.OutcomeUnknown)]
    [InlineData("invoke-error", ErrorCode.OutcomeUnknown)]
    [InlineData("activate-denied", ErrorCode.AccessDenied)]
    public async Task OnlyAReadyReplyWithMatchingProcessEvidenceCanVerifyTheVersion(string scenario, ErrorCode? error)
    {
        Guid clsid = Guid.NewGuid();
        string assembly = typeof(ChildRoles).Assembly.Location;
        string uniqueHost = Path.Combine(Path.GetDirectoryName(assembly)!, $"probe-{clsid:N}.exe");
        File.Copy(Path.ChangeExtension(assembly, ".exe"), uniqueHost);
        Process? expected = null;
        Process? responder = null;
        StaComHost? host = null;
        try
        {
            bool foreign = scenario == "foreign";
            bool high = scenario.StartsWith("high", StringComparison.Ordinal);
            if (foreign || scenario == "ambiguous")
            {
                expected = ChildRoles.StartServer(Guid.NewGuid(), ProbeMode.Normal, uniqueHost);
                await ConfirmRegistrationAsync(expected);
            }
            ProbeMode mode = scenario switch
            {
                "false" => ProbeMode.NotReady,
                "integer" => ProbeMode.IntegerReady,
                "invoke-error" => ProbeMode.InvokeDenied,
                "activate-denied" => ProbeMode.Denied,
                "low-with-point" or "high" or "high-foreign" or "high-replaced" => ProbeMode.CallbackMeasurement,
                "high-sta" => ProbeMode.CallbackSta,
                "high-missing-point" => ProbeMode.CallbackMissingPoint,
                "high-silent" => ProbeMode.CallbackSilent,
                "high-success" => ProbeMode.CallbackUnexpectedSuccess,
                _ => ProbeMode.Normal,
            };
            responder = ChildRoles.StartServer(clsid, mode, foreign ? null : uniqueHost);
            await ConfirmRegistrationAsync(responder);
            if (mode == ProbeMode.CallbackSta)
                Assert.True(await ReadAsync(responder) is "server-apartment=0" or "server-apartment=3");
            string registered = scenario switch
            {
                "absent" => Path.ChangeExtension(uniqueHost, ".absent.exe"),
                "wrong-path" => Path.Combine(Path.GetDirectoryName(uniqueHost)!, "missing", Path.GetFileName(uniqueHost)),
                _ => uniqueHost,
            };
            Version version = Assert.IsType<Version>(ProcessEvidence.ReadVersion(uniqueHost));
            if (scenario == "wrong-version")
                version = new Version(42, 2, 3, 4);
            var contract = new RegisteredContract(clsid, registered, version, Guid.NewGuid(), "1.0", "fixture.tlb", "fixture");
            var approved = new ApprovedBuild(clsid, version, contract.TypeLibraryId, contract.TypeLibraryVersion, contract.TypeLibraryHash);
            DispatchComSession? session = null;
            int snapshots = 0;
            int probes = 0;
            var connectionClock = new ReadinessResultTests.PollingClock();
            ProcessStamp? Sample(string path)
            {
                int attempt = ++snapshots;
                if (scenario == "before-denied" && attempt == 1 || scenario == "after-denied" && attempt == 2)
                    throw new Win32Exception(5);
                if (scenario == "sample-com")
                    throw new COMException("Fixture sample unavailable.", PlatformErrors.AccessDenied);
                if (scenario == "exited" && attempt == 2)
                {
                    End(responder);
                    throw new Win32Exception(5);
                }
                var stamp = ProcessEvidence.Sample(path);
                if (scenario == "zero-pid")
                    return stamp! with { Id = 0 };
                if (scenario == "large-pid")
                    return stamp! with { Id = int.MaxValue };
                if ((scenario is "reused-pid" or "high-replaced") && attempt == 2)
                    return stamp! with { Started = stamp!.Started.AddTicks(1) };
                if (scenario == "replacement" && attempt == 2)
                    return stamp! with { Id = 1 };
                return stamp;
            }

            var profile = ConnectionProfile.Check(contract, approved, () => session?.Reached);
            int? ProxyPid(nint proxy) => scenario switch
            {
                "marshal-denied" => throw new COMException("Fixture denied marshaling.", PlatformErrors.AccessDenied),
                "short-objref" or "wrong-signature" or "wrong-kind" or "wrong-iid" => MalformedProxyPid(scenario, responder.Id),
                "replacement" when snapshots == 2 => 1,
                "high-missing-hint" => ushort.MaxValue - 1,
                "zero-hint" => 0,
                "wrong-then-correct" => snapshots == 1 ? Environment.ProcessId : responder.Id,
                "low-with-point" => responder.Id,
                _ when high => ushort.MaxValue,
                _ => DispatchNative.ProxyPid(proxy),
            };
            StartProofFailure? Probe(nint proxy, int pid)
            {
                Assert.Equal(responder.Id, pid);
                probes++;
                return DispatchNative.CheckCallbackPid(proxy, scenario == "high-foreign" ? Environment.ProcessId : responder.Id);
            }
            host = new StaComHost(() => session = scenario switch
            {
                "matching" => DispatchComSession.Open(contract),
                // Exercise high-PID proof with the real, pinnable fixture PID regardless of allocator state.
                _ => DispatchComSession.Open(contract, Sample, ProxyPid, Probe, high ? 0 : ushort.MaxValue),
            }, TimeProvider.System, Watchdog);
            Assert.Null(profile.Block);
            Assert.Null(profile.VerifyProcess());
            var parts = HostParts.ForThisComputer() with { Clock = connectionClock };
            using var ownership = parts.Ownership;
            parts = ConnectionTools.Register(parts, profile.Block, host, profile.VerifyProcess, () => session?.ProofFailure);
            var capability = Assert.IsType<ICapability>(parts.Capabilities.Find("connect"), exactMatch: false);
            var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "connect", EffectClass.None,
                JsonSerializer.SerializeToElement(new { allow_start = false }));
            Assert.Equal(ErrorCode.StartForbidden, parts.Permission.Check(order));
            Assert.Null(session);

            var start = capability.ExecuteAsync(order with { Arguments = JsonSerializer.SerializeToElement(new { allow_start = true }) });
            if (error == ErrorCode.OutcomeUnknown && scenario is not ("invoke-error" or "integer"))
            {
                await ExpectProofPollAsync(connectionClock, start);
                connectionClock.ExpireStart();
            }
            var result = await start.WaitAsync(Watchdog);
            Assert.Equal("factory-entered", await ReadAsync(responder));
            bool queried = scenario is "high" or "high-sta" or "high-foreign" or "high-success" or "high-replaced";
            string query = $"server-pid={responder.Id} qi=0x80004002";
            if (queried)
                Assert.Equal(query, await ReadAsync(responder));
            if (scenario == "high-success")
                Assert.Equal("unadvise=73", await ReadAsync(responder));
            if (scenario == "high-silent")
                Assert.Equal("advise-without-query", await ReadAsync(responder));
            if (scenario == "high-missing-point")
                Assert.Equal("missing-point", await ReadAsync(responder));
            if (mode is not (ProbeMode.Denied or ProbeMode.IntegerReady) && scenario is not
                ("ambiguous" or "wrong-path" or "foreign" or "high-missing-hint" or "high-foreign" or "wrong-then-correct"))
                Assert.Equal($"ready-called={responder.Id}", await ReadAsync(responder));
            if (scenario is "high" or "high-sta")
                Assert.Equal(query, await ReadAsync(responder));
            Assert.Equal(scenario is "high" or "high-sta" ? 2 : high && scenario != "high-missing-hint" ? 1 : 0, probes);
            var finding = Assert.IsType<ReadinessFinding>(parts.ReadReadiness!());
            if (scenario == "wrong-then-correct")
            {
                Assert.Equal(1, snapshots);
                Assert.Equal(new StartProofFailure(StartProofStep.Ipid, StartProofStatus.Conflict), finding.StartProof?.Failure);
            }
            if (scenario == "exited")
                Assert.Equal(new StartProofFailure(StartProofStep.ProcessHandle, StartProofStatus.Exited, PlatformErrors.AccessDenied), finding.StartProof?.Failure);
            if (scenario == "high-silent")
                Assert.Equal(new StartProofFailure(StartProofStep.Callback, StartProofStatus.Unavailable, unchecked((int)0x80040202)), finding.StartProof?.Failure);
            if (scenario is "before-denied" or "sample-com")
                Assert.Equal(new StartProofFailure(StartProofStep.Sample, StartProofStatus.Unavailable, PlatformErrors.AccessDenied), finding.StartProof?.Failure);
            Assert.Equal(error is null ? SessionState.Ready : SessionState.ReconciliationRequired, finding.State);
            Assert.Equal(error is null ? version : null, profile.VerifyProcess());
            Assert.Equal(error is null ? version : null, finding.WaveLabVersion);
            if (error is { } failure)
                Assert.Equal(failure, Assert.IsType<OrderFailed>(result).Code);
            else
                Assert.IsType<OrderCompleted>(result);
            if (scenario is "after-denied" or "exited" or "reused-pid" or "replacement")
                Assert.Equal(2, snapshots);
            if (expected is not null)
                Assert.False(expected.HasExited);
        }
        finally
        {
            host?.Dispose();
            End(responder);
            End(expected);
            responder?.Dispose();
            expected?.Dispose();
            if (host is not null)
                await host.Completion.WaitAsync(Watchdog);
            File.Delete(uniqueHost);
        }
    }

    private static async Task ConfirmRegistrationAsync(Process child)
    {
        Assert.StartsWith("server-init=0x0000000", await ReadAsync(child));
        Assert.Equal("register=0x00000000", await ReadAsync(child));
    }

    private static Task<string?> ReadAsync(Process child) => child.StandardOutput.ReadLineAsync().WaitAsync(Watchdog);

    private static void End(Process? child)
    {
        if (child is null)
            return;
        if (!child.HasExited)
            child.Kill();
        if (!child.WaitForExit((int)Watchdog.TotalMilliseconds))
            throw new TimeoutException("Disposable COM child did not exit.");
    }
}
