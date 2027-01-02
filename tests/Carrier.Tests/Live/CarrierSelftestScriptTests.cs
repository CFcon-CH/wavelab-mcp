using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Carrier.Live;
using WaveLab.Mcp.Contracts.Errors;
using Xunit;

namespace WaveLab.Mcp.Carrier.Tests.Live;

public sealed class CarrierSelftestScriptTests
{
    private static readonly ResponseContext Context = ScriptHarness.Context("carrier_selftest");

    [Fact]
    public void PublishesTheProbeOnlyOnTheBoundCarrier()
    {
        const string probe = "Probe \"🎧\"\u2028\\";
        var host = new ScriptHarness();
        Run(host, probe);

        Assert.Equal(["openWave", "readSamples", "addMarker"], host.Calls);
        Assert.Equal(ScriptHarness.CarrierPath, host.Call(0)[1].GetString());
        Assert.Equal([0, 0, 3], host.Call(1).EnumerateArray().Skip(1).Select(value => value.GetInt32()));
        Assert.Equal(probe, host.Response(Context).Payload.GetProperty("probe").GetString());
    }

    [Theory]
    [InlineData("foreign", "", "openWave,readSamples")]
    [InlineData("undefined", "", "openWave")]
    [InlineData("null", "", "openWave")]
    [InlineData("0", "", "openWave")]
    [InlineData("carrier", "openWave", "openWave")]
    [InlineData("carrier", "readSamples", "openWave,readSamples")]
    [InlineData("carrier", "addMarker", "openWave,readSamples,addMarker")]
    public void StopsAfterRefusalOrException(string wave, string fault, string calls)
    {
        var host = new ScriptHarness(fault: fault, wave: wave);
        Run(host, "probe");
        Assert.Equal(calls.Split(','), host.Calls);
        Assert.Empty(host.Markers.EnumerateArray());
    }

    [Theory]
    [InlineData("[0.25, -7]")]
    [InlineData("[0.25, -7, 0.125, 1]")]
    [InlineData("[0.25, -7, 0]")]
    [InlineData("[0.25, -7, NaN]")]
    [InlineData("[0.25, -7, Infinity]")]
    [InlineData("[0.25, -7, '1']")]
    [InlineData("null")]
    public void RefusesIncompleteOrInvalidSamples(string samples)
    {
        var host = new ScriptHarness(samples: samples);
        Run(host, "probe");
        Assert.Equal(["openWave", "readSamples"], host.Calls);
        Assert.Empty(host.Markers.EnumerateArray());
    }

    [Fact]
    public void RequiresANonemptySignPattern()
    {
        Assert.Throws<ArgumentException>("signs", () => CarrierSelftestScript.Build(Context, ScriptHarness.CarrierPath, [], "probe"));
        Assert.Throws<ArgumentException>("signs", () => CarrierSelftestScript.Build(Context, ScriptHarness.CarrierPath, [1, 0], "probe"));
    }

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void AppliesTheUtf8BudgetToTheWholeEnvelope(int bytes)
    {
        const string prefix = "\"é🎧";
        var minimum = new ScriptHarness();
        Run(minimum, prefix);
        var probe = prefix + new string('p', bytes - minimum.ResponseBytes().Length);
        var host = new ScriptHarness();
        Run(host, probe);

        var response = host.Response(Context);
        if (bytes <= EnvelopeCodec.MaxBytes)
        {
            Assert.Equal(bytes, host.ResponseBytes().Length);
            Assert.Equal(probe, response.Payload.GetProperty("probe").GetString());
        }
        else
        {
            Assert.Equal(ErrorCode.PayloadTooLarge, response.Error);
        }
    }

    private static void Run(ScriptHarness host, string probe) =>
        host.Run(CarrierSelftestScript.Build(Context, ScriptHarness.CarrierPath, [1, -1, 1], probe));
}
