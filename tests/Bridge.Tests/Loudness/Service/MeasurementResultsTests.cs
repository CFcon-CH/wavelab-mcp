using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Bridge.Loudness.Wav;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Service;

public sealed class MeasurementResultsTests
{
    [Fact]
    public void EveryValueKeepsItsPlaceAndIsNotRounded()
    {
        var source = new LoudnessSource(TimeSpan.FromSeconds(1.5), 96_000, 2, SampleFormat.Float32);
        var result = new LoudnessResult(LoudnessValue.Measured(-23.000123456789), LoudnessValue.Measured(-20), LoudnessValue.Missing("too_short"),
            LoudnessValue.Missing("below_gate"), LoudnessValue.Missing("silent"), source);

        Assert.Equal(new LoudnessMeasurement(new LoudnessReading(-23.000123456789, null), new LoudnessReading(null, MissingReason.TooShort),
            new LoudnessReading(-20, null), new LoudnessReading(null, MissingReason.BelowGate), new LoudnessReading(null, MissingReason.Silent),
            TimeSpan.FromSeconds(1.5), 96_000, 2, SampleFormat.Float32, MeasurementResults.Method), MeasurementResults.Describe(result));
        Assert.DoesNotContain("EBU Mode", MeasurementResults.Method, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("container", ErrorReason.Container)]
    [InlineData("encoding", ErrorReason.Encoding)]
    [InlineData("sample_rate", ErrorReason.SampleRate)]
    [InlineData("channels", ErrorReason.Channels)]
    [InlineData("level", ErrorReason.Level)]
    public void AnUnsupportedFileKeepsItsReason(string reason, ErrorReason expected) =>
        Assert.Equal(new MeasurementFailure(ErrorCode.FileUnsupported, expected), MeasurementResults.Describe(WaveFailure.Unsupported(reason)));

    [Fact]
    public void ADamagedFileHasNoReason() =>
        Assert.Equal(new MeasurementFailure(ErrorCode.FileInvalid, null), MeasurementResults.Describe(WaveFailure.Invalid()));
}
