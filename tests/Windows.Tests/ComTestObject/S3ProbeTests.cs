using System.Diagnostics;
using WaveLab.Mcp.S3Probe;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class S3ProbeTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);

    [Fact]
    public void MissingProcessLeavesDcomParentUnknown()
    {
        bool? parent = LaunchParent.IsDcomLaunch(-1);
        Assert.False(parent.HasValue);
    }

    [Fact]
    public void LookReportsTheFullNumberSeparatelyAndNeverActivates()
    {
        var candidate = new Candidate(65536, DateTime.UnixEpoch, true);
        var deadline = new ProbeDeadline(Watchdog);
        var run = new ProbeRun(NoEffects([candidate]), new Version(1, 0), deadline, TextReader.Null, _ => { });
        var result = run.Execute("look");
        Assert.Equal("look", result.Status);
        Assert.Equal(1, result.MatchingCount);
        var found = Assert.Single(result.Candidates!);
        Assert.Equal(65536, found.Pid);
        Assert.True(found.PidAbove65535);
        Assert.Equal(DateTime.UnixEpoch, found.StartedUtc);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("start-normal")]
    public void ExistingWaveLabRefusesBothStartCommandsBeforeAnyEffect(string command)
    {
        var deadline = new ProbeDeadline(Watchdog);
        var run = new ProbeRun(NoEffects([new(1234, DateTime.UnixEpoch, true)]), new Version(1, 0), deadline,
            TextReader.Null, _ => { });
        Assert.Equal("already_running", run.Execute(command).Status);
    }

    [Theory]
    [InlineData("start-normal", "quit\nquit", "quit", "factory-entered", "quit-called")]
    [InlineData("start-normal", "release", "released")]
    [InlineData("start", "quit", "quit_refused", "factory-entered", "ready")]
    [InlineData("start-unknown-parent", "quit", "quit_refused", "factory-entered", "ready")]
    [InlineData("start", "release", "released", "factory-entered", "ready")]
    [InlineData("start-qualified", "quit\nquit", "quit", "factory-entered", "ready,quit-called")]
    [InlineData("wrong-proof", "quit", "quit_refused", "factory-entered")]
    [InlineData("second-process", "quit", "unexpected_start", "factory-entered")]
    public async Task TheDisposableRealProxyReceivesOnlyTheAdmittedCalls(string scenario, string input, string status,
        string? first = null, string? second = null)
    {
        await using var fixture = new Fixture();
        bool startCom = scenario is "start" or "start-qualified" or "start-unknown-parent";
        ProcessLease Launch() => ProcessLease.Pin(fixture.Start().Id, fixture.Path);
        DispatchComSession Open()
        {
            if (startCom)
                fixture.Start();
            if (scenario == "second-process")
                fixture.Start(Guid.NewGuid());
            return DispatchComSession.Open(fixture.Contract);
        }
        var system = fixture.Operations() with { Launch = Launch, Activate = Open };
        if (scenario == "wrong-proof")
            system = system with { ProxyPid = proxy => DispatchNative.ProxyPid(proxy) + 1 };
        if (scenario == "start-qualified")
            system = system with { HasDcomParent = _ => true }; // Inject only the provenance that this fixture cannot have.
        if (scenario == "start-unknown-parent")
            system = system with { HasDcomParent = _ => null };

        var deadline = new ProbeDeadline(TimeSpan.FromSeconds(4));
        using var line = new StringReader(input);
        var observed = new List<ProbeReport>();
        var result = ProbeDeadline.RunBounded(deadline, () => new ProbeRun(system, fixture.Version, deadline, line, observed.Add)
            .Execute(startCom ? "start" : "start-normal"));
        Assert.Equal(status, result.Status);
        Assert.False(result.ProcessEnded);
        Assert.Single(observed);
        string[] expected = [.. new[] { first, second }.OfType<string>().SelectMany(markers => markers.Split(',')).Select(marker => marker == "ready"
            ? $"ready-called={fixture.First.Id}" : marker)];
        Assert.Equal(expected, await fixture.EndFirstAsync());
        if (scenario == "second-process")
            Assert.Equal(2, result.MatchingCount);
        if (startCom)
        {
            Assert.True(result.Ready);
            bool? parent = scenario switch { "start-qualified" => true, "start-unknown-parent" => null, _ => false };
            Assert.Equal(parent, result.DcomParent);
            Assert.True(result.StartedAfterActivation);
        }
    }

    [Fact]
    public async Task AHighPidWithACorroboratingCallbackAdmitsQuit()
    {
        await using var fixture = new Fixture();
        const int highPid = ushort.MaxValue + 1;
        ProcessLease Launch() => ProcessLease.Pin(fixture.Start(mode: ProbeMode.CallbackMeasurement).Id, fixture.Path, highPid);
        Candidate[] Census() => ProcessLease.Census(fixture.Path).Select(candidate => candidate with { Pid = highPid }).ToArray();
        var system = fixture.Operations() with { Launch = Launch, Census = Census, ProxyPid = _ => ushort.MaxValue };
        var deadline = new ProbeDeadline(TimeSpan.FromSeconds(4));
        using var input = new StringReader("quit");
        var result = ProbeDeadline.RunBounded(deadline, () => new ProbeRun(system, fixture.Version, deadline, input, _ => { })
            .Execute("start-normal"));

        Assert.Equal("quit", result.Status);
        Assert.Equal(highPid, result.Target!.Pid);
        Assert.Equal(ushort.MaxValue, result.IpidPid);
        Assert.Equal(["factory-entered", $"server-pid={fixture.First.Id} qi=0x80004002", "quit-called"], await fixture.EndFirstAsync());
    }

    [Fact]
    public async Task ABlockedRealActivationReachesTheDeadlineWithoutAnotherCall()
    {
        await using var fixture = new Fixture();
        var child = fixture.Start(mode: ProbeMode.Gated);
        // The registered fixture is deliberately absent from the injected preflight snapshot.
        var system = fixture.Operations() with { Census = () => [] };
        var deadline = new ProbeDeadline(TimeSpan.FromSeconds(3));
        var result = ProbeDeadline.RunBounded(deadline, () => new ProbeRun(system, fixture.Version, deadline,
            TextReader.Null, _ => { }).Execute("start"));
        Assert.Equal("deadline_outcome_unknown", result.Status);
        Assert.Equal("factory-entered", await child.StandardOutput.ReadLineAsync().WaitAsync(Watchdog));
        Assert.False(child.HasExited);
        Assert.Empty(await fixture.EndFirstAsync());
    }

    private static ProbeSystem NoEffects(Candidate[] candidates) => new(() => candidates,
        _ => throw new InvalidOperationException("No target expected."), () => throw new InvalidOperationException("No start expected."),
        () => throw new InvalidOperationException("No activation expected."), _ => null, _ => false, _ => false, () => null);

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly List<Process> children = [];
        private readonly Guid id = Guid.NewGuid();
        private bool firstInputClosed;

        public Fixture()
        {
            string assembly = typeof(ChildRoles).Assembly.Location;
            Path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(assembly)!, $"s3-stand-{id:N}.exe");
            File.Copy(System.IO.Path.ChangeExtension(assembly, ".exe"), Path);
            Version = ProcessEvidence.ReadVersion(Path)!;
        }

        public string Path { get; }
        public Version Version { get; }
        public RegisteredContract Contract => new(id, Path, Version, Guid.Empty, "fixture", "fixture.tlb", "fixture");
        public Process First => children[0];

        public Process Start(Guid? clsid = null, ProbeMode mode = ProbeMode.Normal)
        {
            var child = ChildRoles.StartServer(clsid ?? id, mode, Path);
            children.Add(child);
            Assert.StartsWith("server-init=0x0000000", child.StandardOutput.ReadLineAsync().WaitAsync(Watchdog).GetAwaiter().GetResult());
            Assert.Equal("register=0x00000000", child.StandardOutput.ReadLineAsync().WaitAsync(Watchdog).GetAwaiter().GetResult());
            return child;
        }

        public ProbeSystem Operations() => new(() => ProcessLease.Census(Path), pid => ProcessLease.Pin(pid, Path),
            () => throw new InvalidOperationException("Configure a fixture launch."),
            () => DispatchComSession.Open(Contract), DispatchNative.ProxyPid, ProcessLease.UniquePidHint,
            LaunchParent.IsDcomLaunch, () => ProcessEvidence.ReadVersion(Path));

        public async Task<string[]> EndFirstAsync()
        {
            First.StandardInput.Close();
            firstInputClosed = true;
            var output = await First.StandardOutput.ReadToEndAsync().WaitAsync(Watchdog);
            await First.WaitForExitAsync().WaitAsync(Watchdog);
            return output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                foreach (var child in children)
                {
                    using (child)
                    {
                        if (!firstInputClosed || child != First)
                            child.StandardInput.Close();
                        await child.WaitForExitAsync().WaitAsync(Watchdog);
                    }
                }
            }
            finally
            {
                // The hosted runner can report exit before the image file is released.
                // Retry only removal of our own disposable fixture file, not any test command.
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        File.Delete(Path);
                        break;
                    }
                    catch (Exception error) when (attempt < 20 && error is UnauthorizedAccessException or IOException)
                    {
                        await Task.Delay(100);
                    }
                }
            }
        }
    }
}
