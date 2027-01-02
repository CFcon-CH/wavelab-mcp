using System.Buffers.Binary;
using WaveLab.Mcp.Bridge.Loudness.Wav;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Wav;

public sealed class WaveReaderTests
{
    [Theory]
    [InlineData(1, 16, 1, 44100, false)]
    [InlineData(1, 24, 2, 48000, false)]
    [InlineData(1, 32, 1, 88200, true)]
    [InlineData(3, 32, 2, 96000, false)]
    [InlineData(3, 64, 1, 176400, true)]
    [InlineData(1, 24, 2, 192000, true)]
    [InlineData(3, 32, 2, 48000, true)]
    [InlineData(3, 64, 1, 48000, false)]
    public void DecodesSignedSamplesAndPreservesChannelOrder(
        int encoding, int bits, int channels, int rate, bool extended)
    {
        using var wav = WaveFixture.Create(encoding, bits, channels, rate, extended,
            channels == 1 ? [-0.5, 0.25] : [-0.5, 0.25, 0.5, -0.25]);
        var reader = WaveReader.Open(wav);
        Assert.Equal(rate, reader.SampleRate);
        Assert.Equal(channels, reader.Channels);
        Assert.Equal(2, reader.FrameCount);
        double[] decoded = new double[4];
        Assert.Equal(1, reader.ReadFrames(decoded.AsSpan(0, channels)));
        Assert.Equal(-0.5, decoded[0]);
        Assert.Equal(1, reader.ReadFrames(decoded));
        Assert.Equal(channels == 1 ? 0.25 : 0.5, decoded[0]);
        if (channels == 2)
        {
            Assert.Equal(-0.25, decoded[1]);
        }
        Assert.Equal(0, reader.ReadFrames(decoded));
        Assert.True(wav.CanRead);
    }

    [Fact]
    public void ReadsAnOddPcm24ChunkWithoutTreatingThePadAsASample()
    {
        using var wave = WaveFixture.Create(1, 24, 1, 48000, false, [0.5]);
        var reader = WaveReader.Open(wave);
        double[] decoded = new double[1];
        Assert.Equal(1, reader.ReadFrames(decoded));
        Assert.Equal(0.5, decoded[0]);
        Assert.Equal(0, reader.ReadFrames(decoded));
    }

    [Fact]
    public void RefusesAStreamWithoutInput()
    {
        using var wave = new MemoryStream();
        Assert.Equal("file_invalid", Assert.Throws<WaveFailure>(() => WaveReader.Open(wave)).Code);
    }

    [Fact]
    public void RefusesRiffLengthPastTheStreamBeforeScanningChunks()
    {
        using var valid = WaveFixture.Create(1, 16, 1, 48000, false, [0.5]);
        byte[] bytes = valid.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8 + 1));
        using var truncated = new MemoryStream(bytes);

        Assert.Equal("file_invalid", Assert.Throws<WaveFailure>(() => WaveReader.Open(truncated)).Code);
        Assert.Equal(12, truncated.Position);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void RequiresReadableSeekableInput(bool canRead, bool canSeek)
    {
        using var wave = new LimitedWave([], canRead, canSeek);
        Assert.Equal("file_invalid", Assert.Throws<WaveFailure>(() => WaveReader.Open(wave)).Code);
    }

    [Fact]
    public void MapsReadIoFailureToInvalidInput()
    {
        using var wave = new LimitedWave([]) { OnRead = _ => throw new IOException() };
        Assert.Equal("file_invalid", Assert.Throws<WaveFailure>(() => WaveReader.Open(wave)).Code);
    }

    [Fact]
    public void ChecksCancellationBeforeRetryingAShortRead()
    {
        using var original = WaveFixture.Create(3, 64, 2, 48000, false, new double[135000]);
        using var cancel = new CancellationTokenSource();
        using var wave = new LimitedWave(original.ToArray());
        var reader = WaveReader.Open(wave);
        int reads = 0;
        wave.OnRead = count =>
        {
            Assert.InRange(count, 1, 1024 * 1024);
            reads++;
            cancel.Cancel();
        };
        Assert.Throws<OperationCanceledException>(() => reader.ReadFrames(new double[135000], cancel.Token));
        Assert.Equal(1, reads);
    }

    private sealed class LimitedWave(byte[] bytes, bool canRead = true, bool canSeek = true) : MemoryStream(bytes)
    {
        public Action<int>? OnRead { get; set; }
        public override bool CanRead => canRead;
        public override bool CanSeek => canSeek;

        public override int Read(Span<byte> buffer)
        {
            OnRead?.Invoke(buffer.Length);
            return base.Read(buffer[..Math.Min(7, buffer.Length)]);
        }
    }
}
