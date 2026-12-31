using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Meter;

public sealed class LoudnessTimelineTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1.34, 1.66, 5, 3.0, true)]
    [InlineData(0.18, 0.22, 25, 1.0, false)]
    public void RepeatingSignalStaysAtReferenceAtEveryCompleteWindow(
        double loud, double quiet, int repetitions, double from, bool shortTerm)
    {
        using var wave = TestSignals.Tones(48000, 2,
            Enumerable.Range(0, repetitions).SelectMany(_ => new (double, double)[]
                { (loud, -20), (quiet, -30) }).ToArray());
        var values = new List<double>();
        LoudnessMeter.MeasureCore(wave, observe: (frame, m, s) =>
        {
            if (frame >= from * 48000)
                values.Add(Assert.IsType<double>((shortTerm ? s : m).Value));
        });
        Assert.Equal((int)Math.Round(((loud + quiet) * repetitions - from) * 100) + 1, values.Count);
        output.WriteLine($"Soll=-23; Ist={values.Min():R}…{values.Max():R}");
        Assert.All(values, value => Assert.InRange(value, -23.1, -22.9));
    }

    [Theory]
    [InlineData(48000, 3.0, 0.15)]
    [InlineData(44100, 0.4, 0.02)]
    [InlineData(48000, 0.4, 0.02)]
    [InlineData(88200, 0.4, 0.02)]
    [InlineData(96000, 0.4, 0.02)]
    [InlineData(176400, 0.4, 0.02)]
    [InlineData(192000, 0.4, 0.02)]
    public void MeasuresEachShiftedSegmentIndividually(int rate, double duration, double offset)
    {
        double worst = 0;
        for (int i = 0; i < 20; i++)
        {
            using var wave = TestSignals.Tones(rate, 2,
                (offset * i, double.NegativeInfinity), (duration, -23), (1, double.NegativeInfinity));
            var result = LoudnessMeter.Measure(wave);
            double value = Assert.IsType<double>((duration == 3 ? result.MaxShortTerm : result.MaxMomentary).Value);
            worst = Math.Max(worst, Math.Abs(value + 23));
            Assert.InRange(value, -23.1, -22.9);
        }
        output.WriteLine($"Soll=-23; max. abs. Delta={worst:R}");
    }

    [Fact]
    public void ExactMomentaryWindowCanStartBetweenIntegratedHops()
    {
        using var wave = TestSignals.Tones(48000, 2, (0.05, double.NegativeInfinity), (0.4, -23),
            (0.05, double.NegativeInfinity));
        var result = LoudnessMeter.Measure(wave);
        Assert.InRange(Assert.IsType<double>(result.MaxMomentary.Value), -23.1, -22.9);
    }
}
