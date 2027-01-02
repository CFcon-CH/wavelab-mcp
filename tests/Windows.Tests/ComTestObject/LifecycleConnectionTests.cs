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

    [Fact]
    public async Task ReopenAfterProvenExitCreatesANewStaWithProofOfItsOwnComChild()
    {
        Guid clsid = Guid.NewGuid();
        string assembly = typeof(ChildRoles).Assembly.Location;
        string image = Path.Combine(Path.GetDirectoryName(assembly)!, $"lifetime-{clsid:N}.exe");
        string root = Directory.CreateTempSubdirectory("wavelab-lifecycle-").FullName;
        var children = new List<Process>();
        var hosts = new List<IWaveLabHost>();
        var proofs = new List<VerifiedWaveLab?>();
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
                var child = ChildRoles.StartServer(clsid, children.Count == 0 ? ProbeMode.DelayedReady : ProbeMode.Normal, image);
                children.Add(child);
                Assert.StartsWith("server-init=0x0000000", LineAsync(child, CancellationToken.None).WaitAsync(Watchdog).GetAwaiter().GetResult());
                Assert.Equal("register=0x00000000", LineAsync(child, CancellationToken.None).WaitAsync(Watchdog).GetAwaiter().GetResult());
                return DispatchComSession.Open(registered);
            });
            var factory = Assert.IsType<Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify)>>(connection.Factory);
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
                Listen = async (_, _, _, _, stop) =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    return null;
                },
                ReadProcesses = () => new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess },
            };
            parts = ConnectionTools.RegisterLifecycle(parts, connection.Profile.Block, () =>
            {
                var binding = factory();
                hosts.Add(binding.Host);
                Assert.Null(binding.Verify());
                Assert.All(children, child => Assert.True(child.HasExited));
                return (binding.Host, () =>
                {
                    var proof = binding.Verify();
                    proofs.Add(proof);
                    return proof;
                });
            });
            bridge = new BridgeHost(parts);
            Assert.Empty(hosts);
            Assert.Empty(children);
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
                File.Delete(image);
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
