using System.Runtime.CompilerServices;
using WaveLab.Mcp.Bridge.Loudness.Wav;

[assembly: InternalsVisibleTo("Bridge.Tests")]

namespace WaveLab.Mcp.Bridge.Loudness.Meter;

/// <summary>Measures a complete RIFF/WAVE stream without taking ownership of it.</summary>
public static class LoudnessMeter
{
    public static LoudnessResult Measure(Stream stream, CancellationToken cancellationToken = default) =>
        MeasureCore(stream, cancellationToken: cancellationToken);

    internal static LoudnessResult MeasureCore(Stream stream, int framesPerRead = 65536,
        Action<long, LoudnessValue, LoudnessValue>? observe = null, CancellationToken cancellationToken = default)
    {
        var reader = WaveReader.Open(stream, cancellationToken);
        int channels = reader.Channels;
        int rate = reader.SampleRate;
        int hop = rate / 100;
        var windows = new EnergyWindows(reader.FrameCount, hop, observe);
        var weighting = KWeighting.Coefficients(rate);
        var left = new KWeighting(weighting);
        var right = new KWeighting(weighting);
        var peak = new TruePeakMeter(rate, channels, Math.Max(framesPerRead, 32));
        var buffer = new double[framesPerRead * channels];
        double energy = 0;
        int remaining = hop;
        int frames;
        while ((frames = reader.ReadFrames(buffer, cancellationToken)) != 0)
        {
            peak.Add(buffer.AsSpan(0, frames * channels));
            int offset = 0;
            while (offset < frames)
            {
                int take = Math.Min(remaining, frames - offset);
                energy = AddEnergy(buffer.AsSpan(offset * channels, take * channels),
                    channels, energy, ref left, ref right);
                offset += take;
                remaining -= take;
                if (remaining == 0)
                {
                    windows.Add(energy);
                    energy = 0;
                    remaining = hop;
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (reader.FrameCount >= 3L * rate)
            AddRangeSilence(windows, left, right, hop, remaining, energy);
        var source = new LoudnessSource(TimeSpan.FromSeconds((double)reader.FrameCount / rate), rate, channels, reader.Encoding);
        return windows.Finish(peak.Finish(), source);
    }

    private static double AddEnergy(ReadOnlySpan<double> samples, int channels, double energy,
        ref KWeighting left, ref KWeighting right)
    {
        if (channels == 1)
        {
            foreach (double sample in samples)
                energy += left.Energy(sample);
        }
        else
        {
            for (int i = 0; i < samples.Length; i += 2)
                energy += left.Energy(samples[i]) + right.Energy(samples[i + 1]);
        }
        return energy;
    }

    private static void AddRangeSilence(EnergyWindows windows, KWeighting left, KWeighting right,
        int hop, int remaining, double energy)
    {
        // Finish the last partial bucket with actual zero input, including filter decay.
        // A partial bucket after the 1.5 s tail still cannot end a measurement window.
        for (int tick = 0; tick < EnergyWindows.TailHops; tick++)
        {
            for (int i = 0; i < remaining; i++)
                energy += left.Energy(0) + right.Energy(0);
            windows.AddRangeTail(energy);
            remaining = hop;
            energy = 0;
        }
    }
}
