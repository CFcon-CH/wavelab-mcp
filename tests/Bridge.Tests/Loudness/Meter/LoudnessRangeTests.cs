using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Meter;

public sealed class LoudnessRangeTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(44100, -20, -30, 10)]
    [InlineData(48000, -20, -30, 10)]
    [InlineData(88200, -20, -30, 10)]
    [InlineData(96000, -20, -30, 10)]
    [InlineData(176400, -20, -30, 10)]
    [InlineData(192000, -20, -30, 10)]
    [InlineData(48000, -20, -15, 5)]
    [InlineData(48000, -40, -20, 20)]
    [InlineData(48000, -50, -20, 15)]
    public void ReferenceRangeUsesItsOwnGatedDistribution(int rate, int first, int second, int expected)
    {
        using var wave = first == -50
            ? TestSignals.Tones(rate, 2, (20, -50), (20, -35), (20, -20), (20, -35), (20, -50))
            : TestSignals.Tones(rate, 2, (20, first), (20, second));
        var result = LoudnessMeter.Measure(wave).Range;
        double value = Assert.IsType<double>(result.Value);
        output.WriteLine($"Soll={expected}; Ist={value:R}; Delta={value - expected:R}");
        Assert.InRange(value, expected - 1, expected + 1);
    }

    [Fact]
    public void RangeKeepsAudioBeforeTheStartOfItsSilentTailEvenBetweenTicks()
    {
        using var complete = TestSignals.Tones(48000, 2, (3, -40));
        using var partial = TestSignals.Tones(48000, 2, (3, -40), (0.009, -12));
        var baseline = LoudnessMeter.Measure(complete);
        var measured = LoudnessMeter.Measure(partial);
        Assert.Equal(baseline.Integrated, measured.Integrated);
        Assert.Equal(baseline.MaxShortTerm, measured.MaxShortTerm);
        Assert.Equal(baseline.MaxMomentary, measured.MaxMomentary);
        Assert.InRange(Assert.IsType<double>(measured.Range.Value), 0.5, 1.6);
    }

    [Fact]
    public void OnlyRangeReceivesSilentTailAtTheThreeSecondBoundary()
    {
        using var wave = TestSignals.Tones(48000, 2, (3, -23));
        var result = LoudnessMeter.Measure(wave);
        // The two percentile positions in the 16 windows are #3 and #15 (one-based).
        Assert.InRange(Assert.IsType<double>(result.Range.Value), 2.2, 2.4);
        Assert.InRange(Assert.IsType<double>(result.MaxShortTerm.Value), -23.1, -22.9);
    }
}
