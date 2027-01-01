using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class DispatchProcessTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData("matching", null)]
    [InlineData("absent", ErrorCode.VerificationFailed)]
    [InlineData("ambiguous", ErrorCode.VerificationFailed)]
    [InlineData("wrong-path", ErrorCode.VerificationFailed)]
    [InlineData("foreign", ErrorCode.VerificationFailed)]
    [InlineData("exited", ErrorCode.VerificationFailed)]
    [InlineData("replacement", ErrorCode.VerificationFailed)]
    [InlineData("reused-pid", ErrorCode.VerificationFailed)]
    [InlineData("zero-pid", ErrorCode.VerificationFailed)]
    [InlineData("large-pid", ErrorCode.VerificationFailed)]
    [InlineData("before-denied", ErrorCode.VerificationFailed)]
    [InlineData("after-denied", ErrorCode.VerificationFailed)]
    [InlineData("marshal-denied", ErrorCode.VerificationFailed)]
    [InlineData("short-objref", ErrorCode.VerificationFailed)]
    [InlineData("wrong-signature", ErrorCode.VerificationFailed)]
    [InlineData("wrong-kind", ErrorCode.VerificationFailed)]
    [InlineData("wrong-iid", ErrorCode.VerificationFailed)]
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
        WaveLabConnection? connection = null;
        try
        {
            bool foreign = scenario == "foreign";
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
                _ => ProbeMode.Normal,
            };
            responder = ChildRoles.StartServer(clsid, mode, foreign ? null : uniqueHost);
            await ConfirmRegistrationAsync(responder);
            string registered = scenario switch
            {
                "absent" => Path.ChangeExtension(uniqueHost, ".absent.exe"),
                "wrong-path" => Path.Combine(Path.GetDirectoryName(uniqueHost)!, "missing", Path.GetFileName(uniqueHost)),
                _ => uniqueHost,
            };
            Version version = Assert.IsType<Version>(ProcessEvidence.ReadVersion(uniqueHost));
            var contract = new RegisteredContract(clsid, registered, version, Guid.NewGuid(), "1.0", "fixture.tlb", "fixture");
            var approved = new ApprovedBuild(clsid, version, contract.TypeLibraryId, contract.TypeLibraryVersion, contract.TypeLibraryHash);
            DispatchComSession? session = null;
            int snapshots = 0;
            ProcessStamp? Sample(string path)
            {
                int attempt = ++snapshots;
                if (scenario == "before-denied" && attempt == 1 || scenario == "after-denied" && attempt == 2)
                    throw new Win32Exception(5);
                if (scenario == "exited" && attempt == 2)
                    End(responder);
                var stamp = ProcessEvidence.Sample(path);
                if (scenario == "zero-pid")
                    return stamp! with { Id = 0 };
                if (scenario == "large-pid")
                    return stamp! with { Id = stamp!.Id + 65536 };
                if (scenario == "reused-pid" && attempt == 2)
                    return stamp! with { Started = stamp!.Started.AddTicks(1) };
                if (scenario == "replacement" && attempt == 2)
                    return stamp! with { Id = 1 };
                return stamp;
            }

            int? ProxyPid(nint proxy) => scenario switch
            {
                "marshal-denied" => throw new COMException("Fixture denied marshaling.", PlatformErrors.AccessDenied),
                "short-objref" or "wrong-signature" or "wrong-kind" or "wrong-iid" => MalformedProxyPid(scenario, responder.Id),
                "replacement" when snapshots == 2 => 1,
                _ => DispatchNative.ProxyPid(proxy),
            };
            connection = new WaveLabConnection(contract, approved, TimeProvider.System, binding => session = scenario switch
            {
                "matching" => DispatchComSession.Open(binding),
                _ => DispatchComSession.Open(binding, Sample, ProxyPid),
            });
            var profile = connection.Profile;
            Assert.Null(profile.Block);
            Assert.Null(profile.VerifyProcess());
            var parts = HostParts.ForThisComputer();
            using var ownership = parts.Ownership;
            parts = ConnectionTools.RegisterDeferred(parts, profile.Block, connection.Platform, profile.VerifyProcess);
            var capability = Assert.IsType<ICapability>(parts.Capabilities.Find("connect"), exactMatch: false);
            var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "connect", EffectClass.None,
                JsonSerializer.SerializeToElement(new { allow_start = false }));
            Assert.Equal(ErrorCode.StartForbidden, parts.Permission.Check(order));
            Assert.Null(session);

            host = Assert.IsType<StaComHost>(connection.Platform!());
            var result = await capability.ExecuteAsync(order with { Arguments = JsonSerializer.SerializeToElement(new { allow_start = true }) })
                .WaitAsync(Watchdog);
            Assert.Equal("factory-entered", await ReadAsync(responder));
            if (mode is not (ProbeMode.Denied or ProbeMode.IntegerReady))
                Assert.Equal($"ready-called={responder.Id}", await ReadAsync(responder));
            var finding = Assert.IsType<ReadinessFinding>(parts.ReadReadiness!());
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
            connection?.Dispose();
            End(responder);
            End(expected);
            responder?.Dispose();
            expected?.Dispose();
            if (host is not null)
                await host.Completion.WaitAsync(Watchdog);
            File.Delete(uniqueHost);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABlockedProfileNeverObtainsAnActivationBinding(bool foreign)
    {
        var approved = WaveLabConnection.Approved;
        var contract = new RegisteredContract(approved.ClassId, "fixture.exe", new Version(0, 0),
            approved.TypeLibraryId, approved.TypeLibraryVersion, "fixture.tlb", approved.TypeLibraryHash);
        using var connection = new WaveLabConnection(foreign ? contract : null, approved,
            TimeProvider.System, _ => throw new InvalidOperationException("Activation must not be attempted."));
        var parts = ConnectionTools.RegisterDeferred(HostParts.ForThisComputer(), connection.Profile.Block,
            connection.Platform, connection.Profile.VerifyProcess);
        using var ownership = parts.Ownership;
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "connect", EffectClass.None,
            JsonSerializer.SerializeToElement(new { allow_start = true }));
        Assert.Equal(ErrorCode.ProfileMismatch, parts.Permission.Check(order));
        Assert.Null(connection.Platform);
        Assert.Null(connection.Profile.VerifyProcess());
    }

    private static int? MalformedProxyPid(string scenario, int pid)
    {
        byte[] header = new byte[scenario == "short-objref" ? 67 : 68];
        BinaryPrimitives.WriteUInt32LittleEndian(header, scenario == "wrong-signature" ? 0u : 0x574f454du);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), scenario == "wrong-kind" ? 2u : 1u);
        (scenario == "wrong-iid" ? Guid.Empty : new Guid(ComProbe.DispatchId)).ToByteArray().CopyTo(header, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(52), checked((ushort)pid));
        return DispatchNative.ParseProxyPid(header);
    }

    [Fact]
    public void AVariantBoolMustUseTheCanonicalSignedValue()
    {
        Assert.Throws<InvalidOperationException>(() => DispatchNative.DecodeBoolean(11, 1));
    }

    [Fact]
    public void WithoutFileVersionTheStableProcessIsNotProofOfTheBuild()
    {
        string path = Path.GetTempFileName();
        var stamp = new ProcessStamp(1234, DateTime.UtcNow, path);
        var evidence = new ProcessEvidence(path, _ => stamp, _ => stamp.Id);
        try
        {
            Assert.Null(evidence.Confirm(0, stamp));
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Null(evidence.Confirm(0, stamp));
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
