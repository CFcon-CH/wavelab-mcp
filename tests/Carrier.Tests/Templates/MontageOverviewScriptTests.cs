using System.Text.Json;
using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Carrier.Templates;
using WaveLab.Mcp.Carrier.Tests.Live;
using WaveLab.Mcp.Contracts.Errors;
using Xunit;

namespace WaveLab.Mcp.Carrier.Tests.Templates;

public sealed class MontageOverviewScriptTests
{
    private static readonly ResponseContext Context = ScriptHarness.Context("montage_overview");
    private const string ReadCalls = "openMontage,sampleRate,size,numTracks,numChannels,firstClip,clipName,clipPosition,clipSize";

    [Fact]
    public void ReadsTheMontageBeforeOpeningAndBindingTheCarrier()
    {
        var host = new ScriptHarness();
        Run(host);

        Assert.Equal((ReadCalls + ",openWave,readSamples,addMarker").Split(','), host.Calls);
        Assert.Equal(ScriptHarness.MontagePath, host.Call(0)[1].GetString());
        Assert.Equal(ScriptHarness.CarrierPath, host.Call(9)[1].GetString());
        for (var index = 6; index <= 8; index++)
            Assert.Equal(5, host.Call(index)[1].GetInt32());
        var payload = host.Response(Context).Payload;
        Assert.Equal(5, payload.GetPropertyCount());
        Assert.Equal(48000, payload.GetProperty("sample_rate").GetInt32());
        Assert.Equal(125000, payload.GetProperty("length_samples").GetInt32());
        Assert.Equal(9, payload.GetProperty("tracks").GetInt32());
        Assert.Equal(2, payload.GetProperty("channels").GetInt32());
        var clip = payload.GetProperty("first_clip");
        Assert.Equal(3, clip.GetPropertyCount());
        Assert.Equal("Lead \"🎧\"", clip.GetProperty("name").GetString());
        Assert.Equal(100, clip.GetProperty("position_samples").GetInt32());
        Assert.Equal(850, clip.GetProperty("length_samples").GetInt32());
    }

    [Fact]
    public void EmptyMontageHasNoClipLookups()
    {
        var host = new ScriptHarness(firstClip: 0);
        Run(host);
        Assert.Equal("openMontage,sampleRate,size,numTracks,numChannels,firstClip,openWave,readSamples,addMarker".Split(','), host.Calls);
        Assert.Equal(JsonValueKind.Null, host.Response(Context).Payload.GetProperty("first_clip").ValueKind);
    }

    [Theory]
    [InlineData("undefined")]
    [InlineData("null")]
    [InlineData("0")]
    public void MissingMontageNeverOpensTheCarrier(string missing)
    {
        var host = new ScriptHarness(montage: missing);
        Run(host);
        Assert.Equal(["openMontage"], host.Calls);
        Assert.Empty(host.Markers.EnumerateArray());
    }

    [Theory]
    [InlineData("openMontage")]
    [InlineData("sampleRate")]
    [InlineData("size")]
    [InlineData("numTracks")]
    [InlineData("numChannels")]
    [InlineData("firstClip")]
    [InlineData("clipName")]
    [InlineData("clipPosition")]
    [InlineData("clipSize")]
    [InlineData("openWave")]
    [InlineData("readSamples")]
    [InlineData("addMarker")]
    public void ExceptionAbortsWithoutRetryOrMarker(string fault)
    {
        var host = new ScriptHarness(fault: fault);
        Run(host);
        Assert.Equal((ReadCalls + ",openWave,readSamples,addMarker").Split(',').TakeWhile(call => call != fault).Append(fault), host.Calls);
        Assert.Empty(host.Markers.EnumerateArray());
    }

    [Fact]
    public void NeverMarksTheWrongCarrierEvenAfterReadingAMontage()
    {
        var host = new ScriptHarness(wave: "foreign");
        Run(host);
        Assert.Equal((ReadCalls + ",openWave,readSamples").Split(','), host.Calls);
        Assert.Empty(host.Markers.EnumerateArray());
    }

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void UsesTheSameEnvelopeBudgetWithUnicodeClipNames(int bytes)
    {
        const string prefix = "é\"🎧";
        var minimum = new ScriptHarness(clipName: prefix);
        Run(minimum);
        var name = prefix + new string('n', bytes - minimum.ResponseBytes().Length);
        var host = new ScriptHarness(clipName: name);
        Run(host);

        var response = host.Response(Context);
        if (bytes <= EnvelopeCodec.MaxBytes)
        {
            Assert.Equal(bytes, host.ResponseBytes().Length);
            Assert.Equal(name, response.Payload.GetProperty("first_clip").GetProperty("name").GetString());
        }
        else
        {
            Assert.Equal(ErrorCode.PayloadTooLarge, response.Error);
        }
    }

    private static void Run(ScriptHarness host) =>
        host.Run(MontageOverviewScript.Build(Context, ScriptHarness.CarrierPath, [1, -1, 1], ScriptHarness.MontagePath));
}
