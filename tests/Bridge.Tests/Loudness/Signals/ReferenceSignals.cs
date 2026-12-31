namespace WaveLab.Mcp.Bridge.Tests.Loudness.Signals;

internal static class ReferenceSignals
{
    public static double[] PeakTone(int rate, double hz, double phase, double amplitude)
    {
        int fade = rate / 100;
        return Stereo(rate / 4, i => amplitude * Envelope(i, rate / 4, fade) *
            Math.Sin(2 * Math.PI * hz * i / rate + phase * Math.PI / 180));
    }

    public static double[] PeakBurst(int offset)
    {
        // Synthesise a phase-continuous burst at 192 kHz, filter, then take one of four phases.
        const int count = 48000;
        const int start = count / 2;
        const int end = start + 16;
        double Tone(int i)
        {
            int x = i - start;
            int periods = Math.Clamp(x, 0, 16);
            double phase = 2 * Math.PI * ((x - periods) / 24.0 + periods / 16.0) + Math.PI / 8;
            double amplitude = i >= start && i < end ? 1 : 0.5;
            return Envelope(i, count, 1920) * amplitude * Math.Sin(phase);
        }

        const int radius = 64;
        const double bandwidth = 0.24; // 23.04 kHz at 192 kHz
        double[] coefficients = Enumerable.Range(-radius, 2 * radius + 1)
            .Select(i => (i == 0 ? bandwidth : Math.Sin(Math.PI * bandwidth * i) / (Math.PI * i)) *
                (0.5 + 0.5 * Math.Cos(Math.PI * i / radius))).ToArray();
        double sum = coefficients.Sum();
        return Stereo(count / 4, i =>
        {
            double value = 0;
            int center = i * 4 + offset;
            for (int tap = -radius; tap <= radius; tap++)
                value += coefficients[tap + radius] * Tone(center + tap);
            return value / sum;
        });
    }

    private static double Envelope(int i, int count, int fade) =>
        Math.Clamp((double)Math.Min(i, count - 1 - i) / fade, 0, 1);

    private static double[] Stereo(int frames, Func<int, double> value)
    {
        double[] samples = new double[frames * 2];
        for (int i = 0; i < frames; i++)
            samples[2 * i] = samples[2 * i + 1] = value(i);
        return samples;
    }
}
