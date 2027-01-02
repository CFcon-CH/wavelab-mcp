using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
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
    private static readonly string[] CaptureTrace = ["sample", "callback"];
    private static readonly string[] ConfirmTrace = ["sample", "callback", "sample", "callback"];

    [Theory]
    [InlineData(1, PlatformErrors.CallRejected)]
    [InlineData(1, PlatformErrors.RetryLater)]
    [InlineData(2, PlatformErrors.CallRejected)]
    [InlineData(2, PlatformErrors.RetryLater)]
    public Task BusyProcessProofRetriesTheWholeReadinessCheck(int busyAt, int hr) => RunProofPollingAsync(busyAt, hr);

    [Fact]
    public Task BusyAdviseWithoutCallbackUsesTheOriginalStartDeadline() => RunProofPollingAsync(0, PlatformErrors.RetryLater);

    private static async Task RunProofPollingAsync(int busyAt, int hr)
    {
        bool persistent = busyAt == 0;
        Guid clsid = Guid.NewGuid();
        using var child = ChildRoles.StartServer(clsid, persistent ? ProbeMode.CallbackRetryLater : ProbeMode.CallbackMeasurement);
        var clock = new ReadinessResultTests.PollingClock();
        var opened = new List<SafeProcessHandle>();
        StaComHost? host = null;
        try
        {
            await ConfirmRegistrationAsync(child);
            var (contract, stamp) = ReadProofFixture(clsid, child);
            var trace = new List<string>();
            var proxies = new List<nint>();
            int probes = 0;
            DispatchComSession? session = null;
            StartProofFailure? Probe(nint proxy, int pid)
            {
                trace.Add("callback");
                proxies.Add(proxy);
                Assert.Equal(child.Id, pid);
                if (++probes == busyAt)
                    throw new COMException("Fixture rejected the proof call.", hr);
                return DispatchNative.CheckCallbackPid(proxy, pid);
            }
            host = new StaComHost(() => session = DispatchComSession.Open(contract, _ =>
            {
                trace.Add("sample");
                return stamp;
            }, _ => ushort.MaxValue, Probe, directPidLimit: 0, openProcess: pid =>
            {
                var handle = ProcessNative.OpenForObservation(pid);
                opened.Add(handle);
                return handle;
            }), TimeProvider.System, Watchdog);
            int verifications = 0;
            var parts = ProofParts(clock);
            using var ownership = parts.Ownership;
            var start = StartProof(parts, host, () =>
            {
                verifications++;
                return session?.Reached?.FileVersion;
            }, () => session?.ProofFailure);

            await ExpectProofPollAsync(clock, start);
            Assert.Null(session!.Reached);
            Assert.False(Assert.Single(opened).IsClosed);
            Assert.Equal(0, verifications);
            Assert.Equal(busyAt == 2 ? ConfirmTrace : CaptureTrace, trace);
            clock.AdvancePoll();
            if (persistent)
            {
                await ExpectProofPollAsync(clock, start);
                Assert.Null(session.Reached);
                Assert.False(Assert.Single(opened).IsClosed);
                clock.ExpireStart();
                Assert.Equal(ErrorCode.OutcomeUnknown, Assert.IsType<OrderFailed>(await start.WaitAsync(Watchdog)).Code);
                Assert.Equal(0, verifications);
                Assert.Equal(2, probes);
                Assert.Single(proxies.Distinct());
                Assert.Equal("factory-entered", await ReadAsync(child));
                Assert.Equal("advise-without-query", await ReadAsync(child));
                Assert.Equal("advise-without-query", await ReadAsync(child));
                return;
            }

            Assert.IsType<OrderCompleted>(await start.WaitAsync(Watchdog));
            Assert.Equal(1, verifications);
            Assert.Equal(busyAt + 2, probes);
            Assert.Single(proxies.Distinct());
            Assert.Equal(contract.FileVersion, session.Reached?.FileVersion);
            Assert.False(Assert.Single(opened).IsClosed);
            Assert.Equal("factory-entered", await ReadAsync(child));
            string query = $"server-pid={child.Id} qi=0x80004002";
            if (busyAt == 2)
            {
                Assert.Equal(query, await ReadAsync(child));
                Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
            }
            Assert.Equal(query, await ReadAsync(child));
            Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
            Assert.Equal(query, await ReadAsync(child));
        }
        finally
        {
            host?.Dispose();
            End(child);
            if (host is not null)
                await host.Completion.WaitAsync(Watchdog);
        }
        Assert.All(opened, handle => Assert.True(handle.IsClosed));
    }

    [Theory]
    [InlineData(ProbeMode.CallbackMeasurement, false)] // Wrong RPC caller PID.
    [InlineData(ProbeMode.CallbackRejectedAfterQuery, false)] // Rejected callback still counts as observed.
    [InlineData(ProbeMode.CallbackRejectedAfterQuery, true)]
    public async Task OnlyAContradictoryCallbackEndsTheAttemptImmediately(ProbeMode mode, bool matchingCaller)
    {
        Guid clsid = Guid.NewGuid();
        using var child = ChildRoles.StartServer(clsid, mode);
        StaComHost? host = null;
        try
        {
            await ConfirmRegistrationAsync(child);
            var (contract, stamp) = ReadProofFixture(clsid, child);
            int probes = 0;
            DispatchComSession? session = null;
            host = new StaComHost(() => session = DispatchComSession.Open(contract, _ => stamp, _ => ushort.MaxValue, (proxy, pid) =>
            {
                probes++;
                return DispatchNative.CheckCallbackPid(proxy, matchingCaller ? pid : Environment.ProcessId);
            }, directPidLimit: 0), TimeProvider.System, Watchdog);
            var clock = new ReadinessResultTests.PollingClock();
            var parts = ProofParts(clock);
            using var ownership = parts.Ownership;
            var start = StartProof(parts, host, () => session?.Reached?.FileVersion, () => session?.ProofFailure);
            if (matchingCaller)
            {
                await ExpectProofPollAsync(clock, start);
                clock.ExpireStart();
            }
            else
                Assert.Same(start, await Task.WhenAny(start, clock.NextPollAsync()).WaitAsync(Watchdog));
            Assert.Equal(matchingCaller ? ErrorCode.OutcomeUnknown : ErrorCode.VerificationFailed,
                Assert.IsType<OrderFailed>(await start.WaitAsync(Watchdog)).Code);
            Assert.Equal(1, probes);
            Assert.Null(session!.Reached);
            Assert.Equal("factory-entered", await ReadAsync(child));
            Assert.Equal($"server-pid={child.Id} qi=0x80004002", await ReadAsync(child));
        }
        finally
        {
            host?.Dispose();
            End(child);
            if (host is not null)
                await host.Completion.WaitAsync(Watchdog);
        }
    }

    [Theory]
    [InlineData(false)] // Unreadable PID throughout; IsReady never succeeds.
    [InlineData(true)] // Non-busy proof error before IsReady becomes true.
    public async Task NotReadyWithFailedProofWaitsForReadiness(bool recovers)
    {
        Guid clsid = Guid.NewGuid();
        using var child = ChildRoles.StartServer(clsid, recovers ? ProbeMode.CallbackReadyOnSecondCheck : ProbeMode.NotReady);
        var opened = new List<SafeProcessHandle>();
        StaComHost? host = null;
        try
        {
            await ConfirmRegistrationAsync(child);
            var (contract, stamp) = ReadProofFixture(clsid, child);
            int probes = 0;
            DispatchComSession? session = null;
            host = new StaComHost(() => session = DispatchComSession.Open(contract, _ => stamp,
                _ => recovers ? ushort.MaxValue : 0, (proxy, pid) =>
                {
                    if (++probes == 1)
                        throw new COMException("Fixture failed the first proof call.", ProbeSession.Unclassified);
                    return DispatchNative.ProveCallbackPid(proxy, pid);
                }, directPidLimit: 0, openProcess: pid =>
                {
                    var handle = ProcessNative.OpenForObservation(pid);
                    opened.Add(handle);
                    return handle;
                }), TimeProvider.System, Watchdog);
            var clock = new ReadinessResultTests.PollingClock();
            var parts = ProofParts(clock);
            using var ownership = parts.Ownership;
            int verifications = 0;
            var start = StartProof(parts, host, () =>
            {
                verifications++;
                return session?.Reached?.FileVersion;
            }, () => session?.ProofFailure);

            await ExpectProofPollAsync(clock, start);
            Assert.Null(session!.Reached);
            Assert.False(Assert.Single(opened).IsClosed);
            Assert.Equal(0, verifications);
            Assert.Equal("factory-entered", await ReadAsync(child));
            Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
            clock.AdvancePoll();

            if (recovers)
            {
                Assert.IsType<OrderCompleted>(await start.WaitAsync(Watchdog));
                Assert.Equal(1, verifications);
                Assert.Equal(3, probes);
                Assert.Equal(contract.FileVersion, session.Reached?.FileVersion);
                Assert.False(Assert.Single(opened).IsClosed);
                string query = $"server-pid={child.Id} qi=0x80004002";
                Assert.Equal(query, await ReadAsync(child));
                Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
                Assert.Equal(query, await ReadAsync(child));
            }
            else
            {
                await ExpectProofPollAsync(clock, start);
                Assert.Null(session.Reached);
                Assert.False(Assert.Single(opened).IsClosed);
                Assert.Equal($"ready-called={child.Id}", await ReadAsync(child));
                clock.ExpireStart();
                Assert.Equal(ErrorCode.OutcomeUnknown, Assert.IsType<OrderFailed>(await start.WaitAsync(Watchdog)).Code);
                Assert.Equal(0, verifications);
                Assert.Equal(0, probes);
            }
        }
        finally
        {
            host?.Dispose();
            End(child);
            if (host is not null)
                await host.Completion.WaitAsync(Watchdog);
        }
        Assert.All(opened, handle => Assert.True(handle.IsClosed));
    }

    private static async Task ExpectProofPollAsync(ReadinessResultTests.PollingClock clock, Task<OrderAnswer> start)
    {
        var poll = clock.NextPollAsync();
        Assert.Same(poll, await Task.WhenAny(poll, start).WaitAsync(Watchdog));
        Assert.True(await poll);
    }

    private static HostParts ProofParts(TimeProvider clock) => HostParts.ForThisComputer() with
    {
        Clock = clock,
        ReadProcesses = () => new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess },
    };

    private static Task<OrderAnswer> StartProof(HostParts parts, StaComHost host, Func<Version?> verify, Func<StartProofFailure?> readFailure)
    {
        parts = ConnectionTools.Register(parts, null, host, verify, readFailure);
        var connect = Assert.IsType<ICapability>(parts.Capabilities.Find("connect"), exactMatch: false);
        return connect.ExecuteAsync(new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "connect", EffectClass.None,
            JsonSerializer.SerializeToElement(new { allow_start = true })));
    }

    private static (RegisteredContract, ProcessStamp) ReadProofFixture(Guid clsid, System.Diagnostics.Process child)
    {
        string image = child.MainModule!.FileName;
        var version = Assert.IsType<Version>(ProcessEvidence.ReadVersion(image));
        return (new(clsid, image, version, Guid.NewGuid(), "1.0", "fixture.tlb", "fixture"),
            new(child.Id, child.StartTime.ToUniversalTime(), image));
    }
}
