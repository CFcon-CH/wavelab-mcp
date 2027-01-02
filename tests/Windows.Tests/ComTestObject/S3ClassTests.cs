using System.Text.Json;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.S3Probe;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed partial class S3ProbeTests
{
    [Theory]
    [InlineData("same", 2, "classes_observed", true, 0)]
    [InlineData("callback", 2, "classes_observed", true, 0)]
    [InlineData("second", 1, "classes_changed", false, 0)]
    [InlineData("late", 1, "classes_changed", true, 0)]
    [InlineData("missing", 2, "classes_observed", null, unchecked((int)0x80040154))]
    [InlineData("unproved", 2, "classes_observed", null, 0)]
    [InlineData("none", 0, "classes_refused", null, 0)]
    [InlineData("two", 0, "classes_refused", null, 0)]
    public async Task ClassProbeActivatesOnlyUnderTheSingleProcessGuard(string scenario, int activations, string status,
        bool? same, int activationHResult)
    {
        await using var fixture = new Fixture();
        if (scenario != "none")
            fixture.Start(mode: ProbeMode.CallbackMeasurement);
        if (scenario == "two")
            fixture.Start(Guid.NewGuid());
        var calls = new List<Guid>();
        var reports = new List<ProbeReport>();
        int censusAfterActivation = 0;
        (int HResult, nint Proxy) Activate(Guid id)
        {
            calls.Add(id);
            Guid target = fixture.Contract.ClassId;
            if (calls.Count == 1 && scenario is ("second" or "missing"))
            {
                target = Guid.NewGuid();
                if (scenario == "second")
                    fixture.Start(target, ProbeMode.CallbackMeasurement);
            }
            return ClassProbe.ActivateDispatch(target);
        }
        ClassCensus Census()
        {
            if (scenario == "late" && calls.Count == 1 && ++censusAfterActivation == 3)
                fixture.Start(Guid.NewGuid()); // The second observation after release, not the post-activation census.
            var targets = ProcessLease.Census(fixture.Path);
            return new(targets, targets.Length, 1);
        }
        var system = new ClassProbeSystem(Census, Activate, DispatchNative.ProxyPid, DispatchNative.CheckCallbackPid, _ => true);
        system = scenario switch
        {
            "callback" => system with { ProxyPid = _ => ushort.MaxValue, DirectPidLimit = 0 },
            "unproved" => system with { ProxyPid = _ => null },
            _ => system,
        };
        var deadline = new ProbeDeadline(Watchdog);
        var observation = scenario == "late" ? TimeSpan.FromMilliseconds(500) : TimeSpan.Zero;
        var result = ProbeDeadline.RunBounded(deadline, () => new ClassProbe(fixture.Path, system, deadline,
            reports.Add, observation).Run());

        Assert.Equal(status, result.Status);
        Assert.Equal(activations, calls.Count);
        Assert.Equal(activations, reports.Count);
        Assert.Equal(1, result.WaveLabStartupCount);
        Assert.Equal("WaveLab Startup", result.IgnoredProcessName);
        Assert.DoesNotContain(fixture.Path, JsonSerializer.Serialize(result, Json), StringComparison.OrdinalIgnoreCase);
        if (activations == 0)
            Assert.Equal(scenario == "none" ? 0 : 2, result.WaveLabCount);
        Assert.Equal(activations, calls.Distinct().Count());
        AssertMeasurements(result.Classes!, activations, scenario, same, activationHResult);
        if (scenario != "none")
        {
            Assert.False(fixture.First.HasExited);
            var output = await fixture.EndFirstAsync();
            Assert.DoesNotContain(output, line => line.StartsWith("ready-called", StringComparison.Ordinal) || line is "server-ping" or "quit-called");
            if (scenario == "callback")
                Assert.Equal(2, output.Count(line => line.StartsWith("server-pid=", StringComparison.Ordinal)));
        }
    }

    private static void AssertMeasurements(ClassMeasurement[] measurements, int activations, string scenario, bool? same, int hr)
    {
        Assert.Equal(activations, measurements.Length);
        if (activations == 0)
            return;
        var first = measurements[0];
        Assert.Equal("InnerScript", first.ClassName);
        Assert.Equal(hr, first.ActivationHResult);
        Assert.Equal(same, first.SameProcess);
        Assert.Equal(1, first.Before);
        Assert.Equal(scenario == "second" ? 2 : 1, first.ImmediatelyAfter);
        Assert.Equal(scenario is "second" or "late" ? 2 : 1, first.PeakAfterRelease);
        Assert.Equal(scenario == "unproved" ? new StartProofFailure(StartProofStep.Ipid, StartProofStatus.Unavailable) : null,
            first.ProofFailure);
        if (activations == 2)
        {
            Assert.Equal("AudioFile", measurements[1].ClassName);
            Assert.Equal(0, measurements[1].ActivationHResult);
            Assert.Equal(scenario == "unproved" ? null : true, measurements[1].SameProcess);
        }
    }
}
