using System.Buffers.Binary;
using System.Diagnostics;
using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Meter;

internal static class LoudnessBenchmarks
{
    // Called explicitly by a standalone Linux console harness; not an xUnit test.
    public static void Run(TextWriter output)
    {
        const int rate = 48000;
        const int seconds = 3600;
        string path = Path.Combine(Path.GetTempPath(), $"l1-{Guid.NewGuid():N}.wav");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 1 << 16, FileOptions.DeleteOnClose);
        using var writer = new BinaryWriter(file, System.Text.Encoding.ASCII, leaveOpen: true);
        byte[] second = CreateSecond(rate);
        WaveFixture.Header(writer, 1, 24, 2, rate, false, seconds * second.Length);
        for (int i = 0; i < seconds; i++)
            writer.Write(second);
        file.Flush();
        file.Position = 0;
        using var warmup = TestSignals.Tones(rate, 2, (3, -23));
        LoudnessMeter.Measure(warmup);

        using var process = Process.GetCurrentProcess();
        long before = process.WorkingSet64;
        var timer = Stopwatch.StartNew();
        var result = LoudnessMeter.Measure(file);
        timer.Stop();
        process.Refresh();
        long peak = process.PeakWorkingSet64;
        output.WriteLine($"Zeit={timer.Elapsed.TotalSeconds:F3}s; RSS vorher={before}; RSS Spitze={peak}; Zuwachs={peak - before} Bytes");
        if (result.Integrated.Value is null || timer.Elapsed.TotalSeconds > 30 || peak - before > 64_000_000)
            throw new InvalidOperationException("Loudness benchmark exceeded its budget or returned no measurement.");
    }

    private static byte[] CreateSecond(int rate)
    {
        byte[] second = new byte[rate * 6];
        Span<byte> value = stackalloc byte[4];
        for (int i = 0; i < rate; i++)
        {
            double phase = 2 * Math.PI * i / rate;
            for (int ch = 0; ch < 2; ch++)
            {
                int sample = (int)(1_000_000 * (Math.Sin(997 * phase + ch) + 0.2 * Math.Sin(11_981 * phase)));
                BinaryPrimitives.WriteInt32LittleEndian(value, sample);
                value[..3].CopyTo(second.AsSpan(6 * i + ch * 3));
            }
        }
        return second;
    }
}
