using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class VerifiedProcessTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData(false, WaveLabProcessState.Hidden)]
    [InlineData(true, WaveLabProcessState.Visible)]
    public async Task ProvenProcessReportsItsOwnWindowAndExit(bool showWindow, WaveLabProcessState running)
    {
        Guid clsid = Guid.NewGuid();
        using var child = ChildRoles.StartServer(clsid, ProbeMode.Normal, showWindow: showWindow);
        try
        {
            await ConfirmRegistrationAsync(child);
            string image = child.MainModule!.FileName;
            var stamp = new ProcessStamp(child.Id, child.StartTime.ToUniversalTime(), image);
            var contract = Contract(clsid, image);
            DispatchComSession? session = null;
            using var host = new StaComHost(() => session = DispatchComSession.Open(contract, _ => stamp,
                DispatchNative.ProxyPid, DispatchNative.ProveCallbackPid), TimeProvider.System, Watchdog);
            try
            {
                var profile = Profile(contract, () => session?.Reached);
                Assert.Null(profile.VerifyInstance());
                Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
                Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
                Assert.Equal("factory-entered", await ReadAsync(child));
                Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
                var proof = Assert.IsType<VerifiedWaveLab>(profile.VerifyInstance());
                using var lease = proof.Process;
                Assert.Equal(contract.FileVersion, proof.Version);
                Assert.Equal(running, proof.Process.Read());

                using var pinned = new WindowsWaveLabProcess(ProcessNative.OpenForObservation(child.Id), child.Id);
                Assert.True(pinned.Matches(stamp));
                Assert.False(pinned.Matches(stamp with { Path = image + ".different" }));

                host.Dispose();
                await host.Completion.WaitAsync(Watchdog);
                Assert.Null(profile.VerifyInstance());
                Assert.Equal(running, proof.Process.Read());
                // Another instance of the identical executable must not replace the proof.
                using var other = ChildRoles.StartServer(Guid.NewGuid(), ProbeMode.Normal, showWindow: showWindow);
                try
                {
                    await ConfirmRegistrationAsync(other);
                    child.Kill();
                    await child.WaitForExitAsync().WaitAsync(Watchdog);
                    // Exit-code observation may precede the retained object's signalled state.
                    using var deadline = new CancellationTokenSource(Watchdog);
                    while (proof.Process.Read() != WaveLabProcessState.Exited)
                        await Task.Delay(10, deadline.Token);
                    Assert.False(other.HasExited);
                }
                finally { await EndAsync(other); }

                lease.Dispose();
                Assert.Equal(WaveLabProcessState.Unknown, proof.Process.Read());
            }
            finally
            {
                host.Dispose();
                await host.Completion.WaitAsync(Watchdog);
            }
        }
        finally { await EndAsync(child); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SamePidWithDifferentCreationTimeNeverVerifies(bool changeBefore)
    {
        Guid clsid = Guid.NewGuid();
        using var child = ChildRoles.StartServer(clsid, ProbeMode.Normal);
        try
        {
            await ConfirmRegistrationAsync(child);
            string image = child.MainModule!.FileName;
            var contract = Contract(clsid, image);
            DateTime started = child.StartTime.ToUniversalTime();
            int samples = 0;
            ProcessStamp Sample(string _) => new(child.Id, ++samples == (changeBefore ? 1 : 2) ? started.AddTicks(1) : started, image);
            DispatchComSession? session = null;
            using var host = new StaComHost(() => session = DispatchComSession.Open(contract, Sample,
                DispatchNative.ProxyPid, DispatchNative.ProveCallbackPid), TimeProvider.System, Watchdog);
            try
            {
                Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
                Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
                Assert.Equal("factory-entered", await ReadAsync(child));
                Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
                var profile = Profile(contract, () => session?.Reached);
                Assert.Equal(changeBefore ? 1 : 2, samples);
                Assert.Null(profile.VerifyInstance());
                Assert.Null(profile.VerifyProcess());
            }
            finally
            {
                host.Dispose();
                await host.Completion.WaitAsync(Watchdog);
            }
        }
        finally { await EndAsync(child); }
    }

    [Fact]
    public void FailedNativeWaitDoesNotProveThatTheProcessExited()
    {
        using var process = new WindowsWaveLabProcess(new SafeProcessHandle(0, ownsHandle: false), Environment.ProcessId);
        Assert.Equal(WaveLabProcessState.Unknown, process.Read());
        Assert.Null(process.Duplicate());
    }

    [Fact]
    public void VersionOnlyEvidenceRemainsCompatibleButDoesNotVerifyAnInstance()
    {
        Version version = new(1, 2, 3);
        var contract = new RegisteredContract(Guid.NewGuid(), "fixture.exe", version, Guid.NewGuid(), "1.0", "fixture.tlb", "fixture");
        var profile = Profile(contract, () => new ProcessImage(contract.ExecutablePath, version));
        Assert.Equal(version, profile.VerifyProcess());
        Assert.Null(profile.VerifyInstance());
        Assert.Null(ConnectionProfile.Unqualified.VerifyInstance());
    }

    private static RegisteredContract Contract(Guid clsid, string image) =>
        new(clsid, image, Assert.IsType<Version>(ProcessEvidence.ReadVersion(image)), Guid.NewGuid(), "1.0", "fixture.tlb", "fixture");

    private static ConnectionProfile Profile(RegisteredContract contract, Func<ProcessImage?> reached) =>
        ConnectionProfile.Check(contract,
            new(contract.ClassId, contract.FileVersion, contract.TypeLibraryId, contract.TypeLibraryVersion, contract.TypeLibraryHash), reached);

    private static async Task ConfirmRegistrationAsync(Process child)
    {
        Assert.StartsWith("server-init=0x0000000", await ReadAsync(child));
        Assert.Equal("register=0x00000000", await ReadAsync(child));
    }

    private static Task<string?> ReadAsync(Process child) => child.StandardOutput.ReadLineAsync().WaitAsync(Watchdog);

    private static async Task EndAsync(Process child)
    {
        if (!child.HasExited)
            child.Kill();
        await child.WaitForExitAsync().WaitAsync(Watchdog);
    }
}
