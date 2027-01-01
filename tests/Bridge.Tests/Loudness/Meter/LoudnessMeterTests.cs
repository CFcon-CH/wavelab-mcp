using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;
using WaveLab.Mcp.Contracts.Messages;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Meter;

public sealed class LoudnessMeterTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, 16, 44100, 1, false, SampleFormat.Pcm16)]
    [InlineData(1, 24, 48000, 2, false, SampleFormat.Pcm24)]
    [InlineData(1, 32, 88200, 2, true, SampleFormat.Pcm32)]
    [InlineData(3, 32, 96000, 1, true, SampleFormat.Float32)]
    [InlineData(3, 64, 192000, 2, false, SampleFormat.Float64)]
    public void MeasurementReportsSourceFormatAndFullFrameDuration(int tag, int bits, int rate, int channels,
        bool extended, SampleFormat format)
    {
        int frames = rate / 10 + 13; // Includes a partial analysis hop.
        using var wave = WaveFixture.Create(tag, bits, channels, rate, extended, new double[frames * channels]);
        LoudnessSource source = LoudnessMeter.Measure(wave).Source;
        Assert.Equal(TimeSpan.FromSeconds((double)frames / rate), source.Duration);
        Assert.Equal(rate, source.SampleRate);
        Assert.Equal(channels, source.Channels);
        Assert.Equal(format, source.SampleFormat);
    }

    [Theory]
    [InlineData(44100, -23)]
    [InlineData(48000, -23)]
    [InlineData(88200, -23)]
    [InlineData(96000, -23)]
    [InlineData(176400, -23)]
    [InlineData(192000, -23)]
    [InlineData(48000, -33)]
    public void ReferenceToneMeasuresItsCalibratedLevel(int rate, double db)
    {
        using var wave = TestSignals.Tones(rate, 2, (20, db));
        var result = LoudnessMeter.Measure(wave);
        Near(db, result.Integrated);
        Near(db, result.MaxMomentary);
        Near(db, result.MaxShortTerm);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(88200)]
    [InlineData(96000)]
    [InlineData(176400)]
    [InlineData(192000)]
    public void RelativeGateExcludesQuietSections(int rate)
    {
        using var wave = TestSignals.Tones(rate, 2, (10, -36), (60, -23), (10, -36));
        Near(-23, LoudnessMeter.Measure(wave).Integrated);
    }

    [Fact]
    public void ReferenceCaseFourDiscardsBothGroupsOfQuietTones()
    {
        using var wave = TestSignals.Tones(48000, 2, (10, -72), (10, -36), (60, -23), (10, -36), (10, -72));
        Near(-23, LoudnessMeter.Measure(wave).Integrated);
    }

    [Fact]
    public void ReferenceCaseFiveUsesPowerRatherThanDecibelMean()
    {
        using var wave = TestSignals.Tones(48000, 2, (20, -26), (20.1, -20), (20, -26));
        Near(-23, LoudnessMeter.Measure(wave).Integrated);
    }

    [Fact]
    public void KeepsBlocksBetweenTheEightAndTenLuRelativeThresholds()
    {
        using var wave = TestSignals.Tones(48000, 2, (10, -34.5), (10, -23));
        double expected = -23 + 10 * Math.Log10((1 + Math.Pow(10, -1.15)) / 2);
        Near(expected, LoudnessMeter.Measure(wave).Integrated);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(479)]
    [InlineData(480)]
    [InlineData(481)]
    [InlineData(65536)]
    public void ReadPartitionDoesNotChangeAnyResult(int frames)
    {
        using var wave = TestSignals.Tones(48000, 1, (3, -29), (0.117, -19));
        var expected = LoudnessMeter.Measure(wave);
        wave.Position = 0;
        Assert.Equal(expected, LoudnessMeter.MeasureCore(wave, framesPerRead: frames));
    }

    [Fact]
    public void MonoCountsOnceRatherThanAsDualMono()
    {
        using var wave = TestSignals.Tones(48000, 1, (3, -23));
        Near(-23 - 10 * Math.Log10(2), LoudnessMeter.Measure(wave).Integrated);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(-1000)]
    public void SupportsPlusSixtyDbfsWithoutClipping(double sample)
    {
        using var wave = WaveFixture.Create(3, 64, 1, 48000, false, [sample]);
        Near(60, LoudnessMeter.Measure(wave).TruePeak);
    }

    [Fact]
    public void SubnormalSamplesNeverProduceAnInfiniteResult()
    {
        using var wave = WaveFixture.Create(3, 64, 1, 48000, false, [double.Epsilon]);
        var actual = LoudnessMeter.Measure(wave).TruePeak;
        Assert.True(actual.Value is double value ? double.IsFinite(value) : actual.Reason == "silent");
    }

    [Fact]
    public void AbsoluteGateDoesNotAdmitLowEnergyEvenWhenNoLouderSignalExists()
    {
        using var wave = TestSignals.Tones(48000, 2, (3, -72));
        var result = LoudnessMeter.Measure(wave);
        Missing("below_gate", result.Integrated);
        Missing("below_gate", result.Range);
        Near(-72, result.MaxMomentary);
        Near(-72, result.MaxShortTerm);
    }

    [Theory]
    [InlineData(19199, "too_short", "too_short")]
    [InlineData(19200, "silent", "too_short")]
    [InlineData(143999, "silent", "too_short")]
    [InlineData(144000, "silent", "silent")]
    public void EmptyEnergyAndIncompleteWindowsHaveDifferentReasons(int frames, string four, string three)
    {
        using var wave = WaveFixture.Create(1, 16, 1, 48000, false, new double[frames]);
        var result = LoudnessMeter.Measure(wave);
        Missing(four, result.Integrated);
        Missing(four, result.MaxMomentary);
        Missing(three, result.MaxShortTerm);
        Missing(three, result.Range);
        Missing("silent", result.TruePeak);
    }

    private void Near(double expected, LoudnessValue actual)
    {
        Assert.Null(actual.Reason);
        double value = Assert.IsType<double>(actual.Value);
        output.WriteLine($"Soll={expected:R}; Ist={value:R}; Delta={value - expected:R}");
        Assert.InRange(value, expected - 0.1, expected + 0.1);
    }

    private static void Missing(string reason, LoudnessValue value)
    {
        Assert.Equal(reason, value.Reason);
        Assert.Null(value.Value);
    }
}
