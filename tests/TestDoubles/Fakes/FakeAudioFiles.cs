using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.TestDoubles.Fakes;

public enum ReadBehaviour
{
    Answer,
    Fail,
    Block,
}

/// <summary>Audio files without a file system. Counts every access when it arrives, whether or not it ever returns.</summary>
public sealed class FakeAudioFiles(byte[] content) : IAudioFileAccess, IDisposable
{
    private readonly ManualResetEventSlim released = new();
    private int opens;
    private int reads;
    private long bytesRead;

    /// <summary>Refuses every file while set.</summary>
    public MeasurementFailure? Refusal { get; set; }

    public ReadBehaviour Behaviour { get; set; }

    public int Opens => Volatile.Read(ref opens);
    public int Reads => Volatile.Read(ref reads);
    public long BytesRead => Volatile.Read(ref bytesRead);

    /// <summary>Lets all blocked reads return.</summary>
    public void Release() => released.Set();

    public AudioFileOpening Open(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref opens);
        return Refusal is null ? new AudioFileOpening(new AudioFileStream(new Content(this, content)), null) : new AudioFileOpening(null, Refusal);
    }

    public void Dispose() => released.Dispose();

    private sealed class Content(FakeAudioFiles files, byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override int Read(Span<byte> buffer)
        {
            Interlocked.Increment(ref files.reads);
            if (files.Behaviour == ReadBehaviour.Fail)
                throw new IOException("C:\\Kunde\\geheim.wav");
            if (files.Behaviour == ReadBehaviour.Block)
                files.released.Wait();
            int count = base.Read(buffer);
            Interlocked.Add(ref files.bytesRead, count);
            return count;
        }
    }
}
