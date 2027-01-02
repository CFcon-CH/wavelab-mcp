using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Messages;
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
                Assert.Equal(new StartProofFailure(StartProofStep.Version, StartProofStatus.Unavailable),
                    Assert.Throws<StartProofException>(() => profile.VerifyStartInstance()).Failure);
                Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
                Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
                Assert.Equal("factory-entered", await ReadAsync(child));
                Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
                var proof = Assert.IsType<VerifiedWaveLab>(profile.VerifyStartInstance());
                using var lease = proof.Process;
                Assert.Equal(contract.FileVersion, proof.Version);
                Assert.Equal(running, proof.Process.Read());

                using var pinned = new WindowsWaveLabProcess(ProcessNative.OpenForObservation(child.Id), child.Id);
                Assert.True(pinned.Matches(stamp));
                Assert.False(pinned.Matches(stamp with { Id = Environment.ProcessId }));
                Assert.False(pinned.Matches(stamp with { Path = image + ".different" }));
                var noVersion = new ProcessEvidence(image, _ => stamp, _ => child.Id, int.MaxValue, _ => null);
                Assert.Equal(new StartProofFailure(StartProofStep.Version, StartProofStatus.Unavailable),
                    Assert.Throws<StartProofException>(() => noVersion.ConfirmAttempt(0, pinned, (_, _) => null)).Failure);

                host.Dispose();
                await host.Completion.WaitAsync(Watchdog);
                Assert.Null(profile.VerifyInstance());
                Assert.Equal(running, proof.Process.Read());
                // Another instance of the identical executable must not replace the proof.
                using var other = ChildRoles.StartServer(Guid.NewGuid(), ProbeMode.Normal, showWindow: showWindow);
                try
                {
                    await ConfirmRegistrationAsync(other);
                    bool signalledDuringVersion = false;
                    var exitsDuringVersion = new ProcessEvidence(image, _ => stamp, _ => child.Id, int.MaxValue, _ =>
                    {
                        child.Kill();
                        // Exit-code observation may precede the retained object's signalled state.
                        signalledDuringVersion = SpinWait.SpinUntil(() => proof.Process.Read() == WaveLabProcessState.Exited, Watchdog);
                        return contract.FileVersion;
                    });
                    Assert.Equal(new StartProofFailure(StartProofStep.ProcessHandle, StartProofStatus.Exited),
                        Assert.Throws<StartProofException>(() => exitsDuringVersion.ConfirmAttempt(0, pinned, (_, _) => null)).Failure);
                    Assert.True(signalledDuringVersion);
                    Assert.Equal(WaveLabProcessState.Exited, proof.Process.Read());
                    Assert.False(other.HasExited);
                }
                finally { await EndAsync(other); }

                lease.Dispose();
                Assert.Equal(WaveLabProcessState.Unknown, proof.Process.Read());
                pinned.Dispose();
                Assert.Null(pinned.Duplicate());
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
                Assert.Equal(!changeBefore, (await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
                Assert.Equal("factory-entered", await ReadAsync(child));
                if (!changeBefore)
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
        var contract = TransferContract();
        var profile = Profile(contract, () => new ProcessImage(contract.ExecutablePath, contract.FileVersion) { Process = process });
        Assert.Equal(new StartProofFailure(StartProofStep.Attach, StartProofStatus.Unavailable, unchecked((int)0x80070006)),
            Assert.Throws<StartProofException>(() => profile.VerifyStartInstance()).Failure);
        var stamp = new ProcessStamp(Environment.ProcessId, DateTime.UtcNow, "fixture.exe");
        Assert.False(process.Matches(stamp));
        Assert.Equal(new StartProofFailure(StartProofStep.ProcessHandle, StartProofStatus.Unavailable, unchecked((int)0x80070006)),
            process.CheckIdentity(stamp));
        Assert.Equal(WaveLabProcessState.WindowUnknown, ProcessNative.ReadWindowState(int.MaxValue));
    }

    [Theory]
    [InlineData("pid")]
    [InlineData("creation")]
    [InlineData("image")]
    public void FailedHandleReadCannotConfirmProcessIdentity(string step)
    {
        using var handle = new SafeProcessHandle(0, ownsHandle: false);
        var stamp = new ProcessStamp(81, DateTime.UtcNow, "fixture.exe");
        uint ReadId(SafeProcessHandle _)
        {
            Marshal.SetLastPInvokeError(5);
            return step == "pid" ? 0u : (uint)stamp.Id;
        }
        int ReadTimes(SafeProcessHandle _, out long created, out long exited, out long kernel, out long user)
        {
            Assert.NotEqual("pid", step);
            created = stamp.Started.ToFileTimeUtc();
            exited = kernel = user = 0;
            Marshal.SetLastPInvokeError(5);
            return step == "creation" ? 0 : 1;
        }
        int ReadPath(SafeProcessHandle _, uint flags, char[] path, ref uint length)
        {
            Assert.Equal("image", step);
            Marshal.SetLastPInvokeError(5);
            return 0;
        }
        Assert.Equal(new StartProofFailure(StartProofStep.ProcessHandle, StartProofStatus.Unavailable, unchecked((int)0x80070005)),
            ProcessNative.CheckIdentity(handle, stamp, ReadId, ReadTimes, ReadPath));
    }

    [Fact]
    public void VersionOnlyEvidenceRemainsCompatibleButDoesNotVerifyAnInstance()
    {
        var contract = TransferContract();
        var version = contract.FileVersion;
        var profile = Profile(contract, () => new ProcessImage(contract.ExecutablePath, version));
        Assert.Equal(version, profile.VerifyProcess());
        Assert.Null(profile.VerifyInstance());
        Assert.Equal(new StartProofFailure(StartProofStep.Attach, StartProofStatus.Unavailable),
            Assert.Throws<StartProofException>(() => profile.VerifyStartInstance()).Failure);
        Assert.Null(ConnectionProfile.Unqualified.VerifyInstance());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompletedProfileComparisonRejectsDifferentVersionOrPath(bool differentVersion)
    {
        var contract = TransferContract();
        var image = differentVersion ? new ProcessImage(contract.ExecutablePath, new Version(1, 2, 4))
            : new ProcessImage("other.exe", contract.FileVersion);
        var profile = Profile(contract, () => image);
        Assert.Equal(new StartProofFailure(StartProofStep.Version, StartProofStatus.Conflict),
            Assert.Throws<StartProofException>(() => profile.VerifyStartInstance()).Failure);
    }

    private static RegisteredContract TransferContract() =>
        new(Guid.NewGuid(), "fixture.exe", new Version(1, 2, 3), Guid.NewGuid(), "1.0", "fixture.tlb", "fixture");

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
