using System.Numerics;
using WaveLab.Mcp.Bridge.Loudness.Meter;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Meter;

public sealed class KWeightingTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(44100)]
    [InlineData(88200)]
    [InlineData(96000)]
    [InlineData(176400)]
    [InlineData(192000)]
    public void RetainsTheReferenceResponseAcrossTheAudioBand(int rate)
    {
        double worst = 0;
        for (int i = 0; i <= 160; i++)
        {
            double hz = 20 * Math.Pow(500, i / 160.0);
            double reference = Gain(KWeighting.Coefficients(48000), 48000, hz);
            double actual = Gain(KWeighting.Coefficients(rate), rate, hz);
            worst = Math.Max(worst, Math.Abs(actual - reference));
            Assert.InRange(actual - reference, -0.1, 0.1);
        }
        output.WriteLine($"Soll Delta=0 dB; grösstes absolutes Delta={worst:R} dB");
    }

    private static double Gain(IEnumerable<BiquadCoefficients> stages, int rate, double hz)
    {
        Complex z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / rate);
        Complex response = Complex.One;
        foreach (var c in stages)
            response *= (c.B0 + z * (c.B1 + z * c.B2)) / (1 + z * (c.A1 + z * c.A2));
        return 20 * Math.Log10(response.Magnitude);
    }
}
