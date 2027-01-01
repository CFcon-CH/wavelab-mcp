using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Contracts.Tests.Ports;

public sealed class AudioFileStreamTests
{
    [Fact]
    public void AnOpenFileIsReadAndNeverWritten()
    {
        using var files = new FakeAudioFiles([1, 2, 3, 4]);
        AudioFileOpening opening = files.Open("x", CancellationToken.None);
        byte[] buffer = new byte[4];
        using (AudioFileStream file = opening.File!)
        {
            Assert.Null(opening.Failure);
            Assert.Equal((true, true, false, 4L), (file.CanRead, file.CanSeek, file.CanWrite, file.Length));
            Assert.Equal(2, file.Read(buffer.AsSpan(0, 2)));
            Assert.Equal(2, file.Position);
            file.Position = 1;
            Assert.Equal(3, file.Read(buffer, 1, 3));
            Assert.Equal([1, 2, 3, 4], buffer);
            file.Flush();
            Assert.Throws<NotSupportedException>(() => file.SetLength(0));
            Assert.Throws<NotSupportedException>(() => file.Write(buffer, 0, 1));
        }

        Assert.False(opening.File!.CanRead);
        Assert.Equal((1, 5L), (files.Opens, files.BytesRead));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void EveryFailedAccessIsReadFailedAndNamesNoFile(Type error)
    {
        using var file = new AudioFileStream(new BrokenStream((Exception)Activator.CreateInstance(error, "C:\\Kunde\\geheim.wav")!));

        Action[] accesses = [() => _ = file.Length, () => _ = file.Position, () => file.Position = 1, () => _ = file.Read(new byte[1], 0, 1),
            () => _ = file.Read(new Span<byte>(new byte[1]))];

        Assert.All(accesses, access =>
        {
            var failed = Assert.Throws<AudioFileReadException>(access);
            Assert.Equal(new MeasurementFailure(ErrorCode.FileUnavailable, ErrorReason.ReadFailed), failed.Failure);
            Assert.DoesNotContain("geheim", failed.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void AnotherErrorIsNoFailedAccess()
    {
        using var file = new AudioFileStream(new BrokenStream(new InvalidOperationException()));

        Assert.Throws<InvalidOperationException>(() => file.Length);
        Assert.Throws<InvalidOperationException>(() => file.Read(new Span<byte>(new byte[1])));
    }

    [Fact]
    public void TheDoubleRefusesFailsAndCancels()
    {
        var refusal = new MeasurementFailure(ErrorCode.PathNotAllowed, null);
        using var files = new FakeAudioFiles([1]) { Refusal = refusal };
        Assert.Equal(new AudioFileOpening(null, refusal), files.Open("x", CancellationToken.None));

        files.Refusal = null;
        files.Behaviour = ReadBehaviour.Fail;
        using (AudioFileStream file = files.Open("x", CancellationToken.None).File!)
            Assert.Throws<AudioFileReadException>(() => file.Read(new Span<byte>(new byte[1])));

        Assert.Throws<OperationCanceledException>(() => files.Open("x", new CancellationToken(canceled: true)));
        Assert.Equal((2, 1, 0L), (files.Opens, files.Reads, files.BytesRead));
    }

    [Fact]
    public async Task ABlockedReadReturnsOnlyAfterItsRelease()
    {
        using var files = new FakeAudioFiles([1]) { Behaviour = ReadBehaviour.Block };
        using AudioFileStream file = files.Open("x", CancellationToken.None).File!;

        Task<int> read = Task.Run(() => file.Read(new Span<byte>(new byte[1])));
        // Real time on purpose: a read that never arrives must fail the test instead of hanging it.
        Assert.True(SpinWait.SpinUntil(() => files.Reads == 1, TimeSpan.FromSeconds(10)));
        Assert.False(read.IsCompleted);
        files.Release();

        Assert.Equal(1, await read.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private sealed class BrokenStream(Exception error) : MemoryStream
    {
        public override long Length => throw error;

        public override long Position
        {
            get => throw error;
            set => throw error;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw error;

        public override int Read(Span<byte> buffer) => throw error;

        public override long Seek(long offset, SeekOrigin loc) => throw error;
    }
}
