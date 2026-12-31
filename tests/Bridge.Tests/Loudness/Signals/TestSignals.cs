namespace WaveLab.Mcp.Bridge.Tests.Loudness.Signals;

internal static class TestSignals
{
    public const int StandardRate = 48_000;

    public static MemoryStream Tones(int rate, int channels, params (double Seconds, double Db)[] sections)
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        int frames = sections.Sum(section => (int)Math.Round(section.Seconds * rate));
        WaveFixture.Header(writer, 3, 32, channels, rate, false, frames * channels * sizeof(float));
        foreach (var (seconds, db) in sections)
        {
            int count = (int)Math.Round(seconds * rate);
            double amplitude = Math.Pow(10, db / 20);
            for (int i = 0; i < count; i++)
            {
                float sample = (float)(amplitude * Math.Sin(2 * Math.PI * 1000 * i / rate));
                for (int ch = 0; ch < channels; ch++)
                    writer.Write(sample);
            }
        }
        stream.Position = 0;
        return stream;
    }
}
