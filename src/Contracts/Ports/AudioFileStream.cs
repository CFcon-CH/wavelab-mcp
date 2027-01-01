using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>
/// The open file could not be read any further. On purpose no <see cref="IOException"/>: a WAV reader takes that for
/// damaged content. Says nothing about the file, and the original error is dropped because it can name the path.
/// </summary>
public sealed class AudioFileReadException() : Exception("The audio file could not be read.")
{
    public MeasurementFailure Failure { get; } = new(ErrorCode.FileUnavailable, ErrorReason.ReadFailed);
}

/// <summary>Reads an open audio file and reports a failed access as <see cref="AudioFileReadException"/>. Owns the inner stream.</summary>
public sealed class AudioFileStream(Stream inner) : Stream
{
    public override bool CanRead => inner.CanRead;

    public override bool CanSeek => inner.CanSeek;

    public override bool CanWrite => false;

    public override long Length => Access(() => inner.Length);

    public override long Position
    {
        get => Access(() => inner.Position);
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        try
        {
            return inner.Read(buffer);
        }
        catch (Exception error) when (IsFailedAccess(error))
        {
            throw new AudioFileReadException();
        }
    }

    public override long Seek(long offset, SeekOrigin origin) => Access(() => inner.Seek(offset, origin));

    public override void Flush()
    {
        // Nothing is ever written.
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }

    private static T Access<T>(Func<T> access)
    {
        try
        {
            return access();
        }
        catch (Exception error) when (IsFailedAccess(error))
        {
            throw new AudioFileReadException();
        }
    }

    private static bool IsFailedAccess(Exception error) => error is IOException or UnauthorizedAccessException;
}
