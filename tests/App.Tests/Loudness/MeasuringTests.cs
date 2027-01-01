using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.App.Tests.Views;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.LoudnessAccess;
using Xunit.Abstractions;

namespace WaveLab.Mcp.App.Tests.Loudness;

/// <summary>From the click in the window to the answer of a real adapter, with the real bridge and the real file access.</summary>
public sealed class MeasuringTests(ITestOutputHelper report) : IDisposable
{
    private const string Tool = "measure_loudness";
    private const string Secret = "Geheimprojekt";
    private const int SampleRate = 48000;
    private const int Seconds = 6;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private readonly string root = Directory.CreateTempSubdirectory("wavelab-l2b-").FullName;
    private readonly ConcurrentQueue<string> outputs = new();

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task TheFolderChosenInTheWindowDecidesWhatAClientCanMeasure()
    {
        // Only Windows can measure. ProgramTests shows that the window does not offer it elsewhere.
        if (!OperatingSystem.IsWindows())
            return;
        string chosen = Directory.CreateDirectory(Path.Combine(root, Secret)).FullName;
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(chosen, "Album")).FullName, "Titel.wav");
        WriteTone(file);
        byte[] content = await File.ReadAllBytesAsync(file);
        var written = File.GetLastWriteTimeUtc(file);

        var folders = new FolderChoice(Path.Combine(root, "data", "folder.txt"), LoudnessFileAccess.Choose);
        var parts = Program.WithMeasuring(HostParts.ForThisComputer(), folders);
        using var files = new ObservedFiles(parts.AudioFiles);
        var host = new BridgeHost(parts with { AudioFiles = files });
        try
        {
            MainWindow? window = null;
            await HeadlessApp.RunAsync(() => window = FolderSectionTests.Open(host, folders));
            await using var client = await ConnectAsync("Adapter.dll");
            await UntilAsync(async () => (await client.CallToolAsync("wavelab_status")).IsError != true);
            Assert.DoesNotContain(Tool, await ListAsync(client));

            await HeadlessApp.RunAsync(() => FolderSectionTests.Pick(window!, chosen));
            await UntilAsync(async () => (await ListAsync(client)).Contains(Tool));
            AssertTone(await MeasureAsync(client, file));
            Assert.Equal(1, files.Opens);

            await using (var low = await ConnectAsync("App.Tests.dll", ChildRoles.LowIntegrityAdapter))
                AssertRefused("client_not_authorized: ", await MeasureAsync(low, file));
            Assert.Contains(LowIntegrity.Report + LowIntegrity.Level, outputs);
            Assert.Equal(1, files.Opens);

            files.Hold();
            var running = MeasureAsync(client, file);
            await files.Opened.WaitAsync(Limit);
            await HeadlessApp.RunAsync(() => FolderSectionTests.After(window!, FolderTexts.TurnOff));
            AssertRefused("measurement_off: ", await running.WaitAsync(Limit));
            files.Release();
            Assert.Equal(2, files.Opens);

            AssertRefused("measurement_off: ", await MeasureAsync(client, file));
            Assert.Equal(2, files.Opens);
            Assert.DoesNotContain(Tool, await ListAsync(client));
            outputs.Enqueue((await client.CallToolAsync("diagnostics")).StructuredContent!.Value.GetRawText());
        }
        finally
        {
            files.Release();
            await host.StopAsync();
        }

        // The dropped measurement closes its file once its thread has noticed the end.
        await UntilAsync(() => Task.FromResult(IsFree(file)));
        Assert.Equal(content, await File.ReadAllBytesAsync(file));
        Assert.Equal(written, File.GetLastWriteTimeUtc(file));
        Assert.All(outputs, report.WriteLine);
        Assert.All(outputs, output => Assert.DoesNotContain(Secret, output, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>1 kHz at -23 dBFS on both channels is -23 LUFS, as in the first case of EBU Tech 3341.</summary>
    private static void WriteTone(string file)
    {
        const int frameBytes = 4;
        const int dataBytes = Seconds * SampleRate * frameBytes;
        using var writer = new BinaryWriter(File.Create(file));
        writer.Write("RIFF"u8);
        writer.Write(36 + dataBytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(SampleRate);
        writer.Write(SampleRate * frameBytes);
        writer.Write((short)frameBytes);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataBytes);
        double level = short.MaxValue * Math.Pow(10, -23 / 20.0);
        for (int frame = 0; frame < Seconds * SampleRate; frame++)
        {
            short sample = (short)Math.Round(level * Math.Sin(2 * Math.PI * 1000 * frame / SampleRate));
            writer.Write(sample);
            writer.Write(sample);
        }
    }

    private static void AssertTone(CallToolResult result)
    {
        Assert.NotEqual(true, result.IsError);
        var data = result.StructuredContent!.Value;
        Assert.InRange(Value("integrated_lufs"), -23.1, -22.9);
        Assert.InRange(Value("max_short_term_lufs"), -23.1, -22.9);
        Assert.InRange(Value("max_momentary_lufs"), -23.1, -22.9);
        // Not zero: 1.5 s of silence are appended for the range. Of 46 windows the sixth lowest counts, it has 2 s of tone in 3 s.
        Assert.Equal(10 * Math.Log10(3 / 2.0), Value("loudness_range_lu"), 0.01);
        Assert.InRange(Value("max_true_peak_dbtp"), -23.4, -22.8);
        Assert.Equal((Seconds * 1000, SampleRate, 2, "pcm16"), (data.GetProperty("duration_ms").GetInt32(),
            data.GetProperty("sample_rate_hz").GetInt32(), data.GetProperty("channels").GetInt32(), data.GetProperty("sample_format").GetString()));

        double Value(string name) => data.GetProperty(name).GetProperty("value").GetDouble();
    }

    private static void AssertRefused(string start, CallToolResult result)
    {
        Assert.Equal(true, result.IsError);
        Assert.StartsWith(start, TextsOf(result)[0], StringComparison.Ordinal);
    }

    private static string[] TextsOf(CallToolResult result) => [.. result.Content.OfType<TextContentBlock>().Select(block => block.Text)];

    private static async Task<string[]> ListAsync(McpClient client) => [.. (await client.ListToolsAsync()).Select(tool => tool.Name)];

    private static async Task UntilAsync(Func<Task<bool>> reached)
    {
        var waited = Stopwatch.StartNew();
        while (!await reached())
        {
            Assert.True(waited.Elapsed < Limit);
            await Task.Delay(100);
        }
    }

    private static bool IsFree(string file)
    {
        try
        {
            using var alone = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private Task<McpClient> ConnectAsync(string program, string? role = null) => McpClient.CreateAsync(new StdioClientTransport(
        new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, program)],
            EnvironmentVariables = new Dictionary<string, string?> { [ChildRoles.Variable] = role },
            StandardErrorLines = outputs.Enqueue,
        }));

    private async Task<CallToolResult> MeasureAsync(McpClient client, string file)
    {
        var result = await client.CallToolAsync(Tool, new Dictionary<string, object?> { ["path"] = file });
        outputs.Enqueue(JsonSerializer.Serialize(TextsOf(result)));
        return result;
    }

    /// <summary>The real file access. Counts the openings and can keep one measurement waiting with its file open.</summary>
    private sealed class ObservedFiles(IAudioFileAccess files) : IAudioFileAccess, IDisposable
    {
        private readonly TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim passage = new(initialState: true);
        private int opens;

        public int Opens => Volatile.Read(ref opens);

        /// <summary>A file was opened after <see cref="Hold"/>.</summary>
        public Task Opened => opened.Task;

        public void Hold() => passage.Reset();

        public void Release() => passage.Set();

        public AudioFileOpening Open(string path, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref opens);
            var opening = files.Open(path, cancellationToken);
            if (!passage.IsSet)
            {
                opened.SetResult();
                // No cancellation here: a hanging access does not end by itself either.
                passage.Wait(Limit, CancellationToken.None);
            }
            return opening;
        }

        public void Dispose() => passage.Dispose();
    }
}
