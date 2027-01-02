using System.Diagnostics;
using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed partial class ConnectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoMatchingRegistrationSuppliesNoFactoryOrActivation(bool foreign)
    {
        var contract = new RegisteredContract(Guid.NewGuid(), "fixture.exe", Version, Guid.NewGuid(), "1.2", "fixture.tlb", "observed");
        var approved = new ApprovedBuild(contract.ClassId, Version, contract.TypeLibraryId, contract.TypeLibraryVersion, "different");
        var connection = new WaveLabConnection(foreign ? contract : null, approved, TimeProvider.System,
            _ => throw new InvalidOperationException("An unqualified profile cannot activate."));
        Assert.Null(connection.Factory);
        var parts = HostParts.ForThisComputer();
        using var ownership = parts.Ownership;
        parts = ConnectionTools.RegisterLifecycle(parts, connection.Profile.Block, connection.Factory);
        Assert.Equal(ErrorCode.ProfileMismatch, parts.Permission.Check(new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            1, "connect", EffectClass.None, JsonSerializer.SerializeToElement(new { allow_start = true }))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartWithStartupHelperReportsProofFailureOrAllowsReopenAfterExit(bool failProof)
    {
        Guid clsid = Guid.NewGuid();
        string assembly = typeof(ChildRoles).Assembly.Location;
        string image = Path.Combine(Path.GetDirectoryName(assembly)!, $"lifetime-{clsid:N}.exe");
        string root = Directory.CreateTempSubdirectory("wavelab-lifecycle-").FullName;
        var children = new List<Process>();
        var hosts = new List<IWaveLabHost>();
        var proofs = new List<VerifiedWaveLab?>();
        Func<CancellationToken, ValueTask<BridgeMessage>>? diagnose = null;
        BridgeHost? bridge = null;
        try
        {
            File.Copy(Path.ChangeExtension(assembly, ".exe"), image);
            Version version = Assert.IsType<Version>(ProcessEvidence.ReadVersion(image));
            var contract = new RegisteredContract(clsid, image, version, Guid.NewGuid(), "1.2", "fixture.tlb", "fixture-hash");
            var approved = new ApprovedBuild(clsid, version, contract.TypeLibraryId, contract.TypeLibraryVersion, contract.TypeLibraryHash);
            var connection = new WaveLabConnection(contract, approved, TimeProvider.System, registered =>
            {
                // Only the activation request starts this disposable server, never the host factory.
                var child = ChildRoles.StartServer(clsid, children.Count == 0 && !failProof ? ProbeMode.DelayedReady : ProbeMode.Normal, image);
                children.Add(child);
                Assert.StartsWith("server-init=0x0000000", LineAsync(child, CancellationToken.None).WaitAsync(Watchdog).GetAwaiter().GetResult());
                Assert.Equal("register=0x00000000", LineAsync(child, CancellationToken.None).WaitAsync(Watchdog).GetAwaiter().GetResult());
                if (!failProof)
                    return DispatchComSession.Open(registered);
                int samples = 0;
                return DispatchComSession.Open(registered, ProcessEvidence.Sample,
                    _ => ++samples == 1 ? child.Id : child.Id + 1, DispatchNative.CheckCallbackPid, directPidLimit: int.MaxValue);
            });
            var factory = Assert.IsType<Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure)>>(connection.Factory);
            var platform = HostPlatforms.Detect();
            var folders = new SessionFolders(root, SessionFolders.PilotVersion);
            using (var setup = new SessionOwnership(platform, folders))
            {
                Assert.Null(setup.Acquire());
                Assert.Equal(SetupOutcome.Completed,
                    await new SessionSetup(setup, folders, platform, TimeProvider.System).InstallAsync(new FixtureProof()));
            }
            HostParts parts = new(platform, new SessionOwnership(platform, folders), folders, HostPlatforms.CurrentProcess())
            {
                Listen = async (_, dispatch, _, _, stop) =>
                {
                    diagnose = token => dispatch(Guid.NewGuid(), new DiagnosticsRequest(Guid.NewGuid()), token);
                    await Task.Delay(Timeout.InfiniteTimeSpan, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    return null;
                },
                ReadProcesses = () => CensusWithStartupHelper(children.LastOrDefault()),
            };
            parts = ConnectionTools.RegisterLifecycle(parts, connection.Profile.Block, () =>
            {
                var binding = factory();
                hosts.Add(binding.Host);
                Assert.Null(binding.ReadFailure());
                if (!failProof)
                    Assert.Equal(new(StartProofStep.Version, StartProofStatus.Unavailable),
                        Assert.Throws<StartProofException>(() => binding.Verify()).Failure);
                Assert.All(children, child => Assert.True(child.HasExited));
                return (binding.Host, () =>
                {
                    var proof = binding.Verify();
                    proofs.Add(proof);
                    return proof;
                }, binding.ReadFailure);
            });
            bridge = new BridgeHost(parts);
            Assert.Empty(hosts);
            Assert.Empty(children);
            if (failProof)
            {
                await AssertFailedProofAsync(bridge, diagnose!);
                var child = Assert.Single(children);
                Assert.Equal("factory-entered", await LineAsync(child, CancellationToken.None).WaitAsync(Watchdog));
                Assert.Equal($"ready-called={child.Id}", await LineAsync(child, CancellationToken.None).WaitAsync(Watchdog));
                Assert.Empty(proofs);
                return;
            }
            for (int start = 0; start < 2; start++)
            {
                await bridge.OpenWaveLabAsync().WaitAsync(Watchdog);
                Assert.Equal(WaveLabOpening.ConnectedHidden, bridge.Read().WaveLabOpening);
                Assert.Equal(start + 1, hosts.Count);
                Assert.Equal(start + 1, proofs.Count);
                Assert.Equal(start + 1, children.Count);
                var proof = Assert.IsType<VerifiedWaveLab>(proofs[start]);
                var child = children[start];
                Assert.Equal(version, parts.ReadReadiness!()!.WaveLabVersion);
                Assert.Equal(WaveLabProcessState.Hidden, proof.Process.Read());
                Assert.Equal("factory-entered", await LineAsync(child, CancellationToken.None).WaitAsync(Watchdog));
                Assert.Equal($"ready-called={child.Id}", await LineAsync(child, CancellationToken.None).WaitAsync(Watchdog));
                if (start == 0)
                    Assert.Equal($"ready-called={child.Id}", await LineAsync(child, CancellationToken.None).WaitAsync(Watchdog));
                child.StandardInput.Close();
                await child.WaitForExitAsync().WaitAsync(Watchdog);
                using var limit = new CancellationTokenSource(Watchdog);
                while (bridge.Read().WaveLabOpening != WaveLabOpening.Closed)
                    await Task.Delay(10, limit.Token);
                Assert.True(hosts[start].Completion.IsCompletedSuccessfully);
            }
            Assert.NotSame(hosts[0], hosts[1]);
            Assert.NotSame(proofs[0]!.Process, proofs[1]!.Process);
            Assert.Equal(WaveLabQuit.Allowed, bridge.RequestQuit(false));
        }
        finally
        {
            try
            {
                if (bridge is not null)
                    await bridge.StopAsync().WaitAsync(Watchdog);
            }
            finally
            {
                foreach (var child in children)
                {
                    using (child)
                    {
                        if (!child.HasExited)
                            child.Kill();
                        await child.WaitForExitAsync().WaitAsync(Watchdog);
                    }
                }
                await DeleteFixtureImageAsync(image);
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static async Task DeleteFixtureImageAsync(string image)
    {
        using var limit = new CancellationTokenSource(Watchdog);
        while (true)
        {
            try
            {
                File.Delete(image);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && !limit.IsCancellationRequested)
            {
                await Task.Delay(50, limit.Token);
            }
        }
    }

    private static Dictionary<int, string> CensusWithStartupHelper(Process? child)
    {
        var processes = new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess };
        if (child is not null && !child.HasExited)
        {
            processes.Add(child.Id, "WaveLab13");
            // Inject only the helper's census entry. Activation and both COM proof passes use the real fixture.
            processes.Add(int.MaxValue, "WaveLab Startup");
        }
        return processes;
    }

    private static async Task AssertFailedProofAsync(BridgeHost bridge, Func<CancellationToken, ValueTask<BridgeMessage>> diagnose)
    {
        var opening = bridge.OpenWaveLabAsync();
        using var limit = new CancellationTokenSource(Watchdog);
        async Task<StartProofFinding?> ReadFinding() =>
            Assert.IsType<DiagnosticsReport>(await diagnose(limit.Token)).Readiness?.StartProof;
        StartProofFinding? finding;
        while ((finding = await ReadFinding()) is null)
            await Task.Delay(10, limit.Token);
        Assert.Equal(new(StartProofStep.Ipid, StartProofStatus.Conflict), finding.Failure);
        Assert.Equal(1, finding.Attempt);
        await opening.WaitAsync(limit.Token);
        Assert.Equal(ErrorCode.VerificationFailed, bridge.Read().OpenFinding);
    }
}
