using System.Buffers.Binary;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Bridge.Loudness.Wav;

internal sealed class WaveReader(Stream stream, WaveFormat format, uint size)
{
    private const int MaxReadBytes = 1024 * 1024;
    private readonly byte[] _buffer = new byte[Math.Min(size, MaxReadBytes)];
    private long _remaining = size;

    public int SampleRate => format.SampleRate;
    public int Channels => format.Channels;
    public SampleFormat Encoding => format.Encoding;
    public long FrameCount => size / format.FrameBytes;

    public static WaveReader Open(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
            throw WaveFailure.Invalid();
        long start = stream.Position;
        Span<byte> header = stackalloc byte[12];
        Read(stream, header, cancellationToken);
        if (!header[..4].SequenceEqual("RIFF"u8))
            throw WaveFailure.Unsupported("container");
        long length = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) + 8L;
        if (length < 12 || length > stream.Length - start || !header[8..].SequenceEqual("WAVE"u8))
            throw WaveFailure.Invalid();
        return ScanChunks(stream, start + length, cancellationToken);
    }

    private static WaveReader ScanChunks(Stream stream, long end, CancellationToken cancellationToken)
    {
        WaveFormat? format = null;
        long data = -1;
        uint size = 0;
        int count = 0;
        Span<byte> chunk = stackalloc byte[8];
        while (stream.Position < end)
        {
            if (++count > 1024)
                throw WaveFailure.Unsupported("container");
            var (bytes, padded) = ReadChunk(stream, chunk, end, cancellationToken);
            long position = stream.Position;
            var type = chunk[..4];
            if (type.SequenceEqual("fmt "u8))
                format = ReadFormat(stream, bytes, format.HasValue, cancellationToken);
            else if (type.SequenceEqual("data"u8))
            {
                if (data >= 0 || bytes == 0)
                    throw WaveFailure.Invalid();
                data = position;
                size = bytes;
            }
            stream.Position = position + padded;
        }
        if (format is not WaveFormat descriptor || data < 0 || size % descriptor.FrameBytes != 0)
            throw WaveFailure.Invalid();
        stream.Position = data;
        return new(stream, descriptor, size);
    }

    private static (uint Size, long Padded) ReadChunk(Stream stream, Span<byte> chunk,
        long end, CancellationToken cancellationToken)
    {
        if (end - stream.Position < chunk.Length)
            throw WaveFailure.Invalid();
        Read(stream, chunk, cancellationToken);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
        long padded = (long)size + (size & 1);
        if (padded > end - stream.Position)
            throw WaveFailure.Invalid();
        return (size, padded);
    }

    private static WaveFormat ReadFormat(Stream stream, uint size, bool duplicate, CancellationToken cancellationToken)
    {
        if (duplicate || size < 16)
            throw WaveFailure.Invalid();
        Span<byte> format = stackalloc byte[40];
        Read(stream, format[..(int)Math.Min(size, 40)], cancellationToken);
        return WaveFormat.Parse(format, size);
    }

    public int ReadFrames(Span<double> samples, CancellationToken cancellationToken = default)
    {
        int frames = (int)Math.Min(_remaining / format.FrameBytes,
            Math.Min(samples.Length / Channels, _buffer.Length / format.FrameBytes));
        if (frames == 0)
            return 0;
        int count = frames * format.FrameBytes;
        var bytes = _buffer.AsSpan(0, count);
        Read(stream, bytes, cancellationToken);
        WaveSamples.Decode(bytes, samples[..(frames * Channels)], format.Encoding);
        _remaining -= count;
        return frames;
    }

    private static void Read(Stream stream, Span<byte> bytes, CancellationToken cancellationToken)
    {
        while (!bytes.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count;
            try
            {
                count = stream.Read(bytes);
            }
            catch (IOException)
            {
                throw WaveFailure.Invalid();
            }
            if (count == 0)
                throw WaveFailure.Invalid();
            bytes = bytes[count..];
        }
    }
}
