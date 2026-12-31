using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Meter;

public sealed class TruePeakTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(44100, 4, 0, 0.5, -6)]
    [InlineData(48000, 4, 0, 0.5, -6)]
    [InlineData(88200, 4, 0, 0.5, -6)]
    [InlineData(96000, 4, 0, 0.5, -6)]
    [InlineData(176400, 4, 0, 0.5, -6)]
    [InlineData(192000, 4, 0, 0.5, -6)]
    [InlineData(48000, 4, 45, 0.5, -6)]
    [InlineData(48000, 6, 60, 0.5, -6)]
    [InlineData(48000, 8, 67.5, 0.5, -6)]
    [InlineData(48000, 4, 45, 1.41, 3)]
    public void MeasuresTruePeakOfReferenceTones(int rate, int divisor, double phase, double amplitude, double db)
    {
        Near(db, ReferenceSignals.PeakTone(rate, (double)rate / divisor, phase, amplitude), rate, 0.4, 0.2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void MeasuresSinglePeriodBetweenSamples(int offset)
    {
        Near(0, ReferenceSignals.PeakBurst(offset), 48000, 0.4, 0.2);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(88200)]
    [InlineData(96000)]
    [InlineData(176400)]
    [InlineData(192000)]
    public void TracksSineThroughTwentyKilohertzAcrossPhases(int rate)
    {
        foreach (int hz in new[] { 1000, 10000, 18000, 20000 })
            foreach (double phase in new[] { 0.0, 22.5, 45, 67.5 })
                Near(20 * Math.Log10(0.5), ReferenceSignals.PeakTone(rate, hz, phase, 0.5), rate, 0.3, 0.3);
    }

    private void Near(double expected, double[] signal, int rate, double below, double above)
    {
        using var wave = WaveFixture.Create(3, 32, 2, rate, false, signal);
        double value = Assert.IsType<double>(LoudnessMeter.Measure(wave).TruePeak.Value);
        output.WriteLine($"Soll={expected:R}; Ist={value:R}; Delta={value - expected:R}");
        Assert.InRange(value, expected - below, expected + above);
    }
}
