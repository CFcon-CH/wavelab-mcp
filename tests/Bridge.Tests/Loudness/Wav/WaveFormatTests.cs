using System.Buffers.Binary;
using WaveLab.Mcp.Bridge.Loudness.Wav;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Wav;

public sealed class WaveFormatTests
{
    [Theory]
    [InlineData(0, 0, "container")]
    [InlineData(20, 6, "encoding")]
    [InlineData(22, 3, "channels")]
    [InlineData(24, 32000, "sample_rate")]
    [InlineData(34, 8, "encoding")]
    public void UnsupportedFormatsNameTheirBoundary(int offset, int value, string reason)
    {
        using var wave = Mutate(offset, value);
        var error = Assert.Throws<WaveFailure>(() => WaveReader.Open(wave));
        Assert.Equal("file_unsupported", error.Code);
        Assert.Equal(reason, error.Reason);
    }

    [Theory]
    [InlineData(4, 3)] // no room for the form type
    [InlineData(8, 0)] // not a WAVE form
    [InlineData(12, 0)] // missing format
    [InlineData(16, 15)] // format too short
    [InlineData(32, 3)] // invalid block alignment
    [InlineData(36, 0)] // missing data
    [InlineData(36, 0x20746d66)] // second format
    [InlineData(40, 0)] // empty data
    [InlineData(40, 1)] // unaligned frame
    [InlineData(40, 10)] // chunk crosses RIFF end
    public void RefusesInvalidHeaders(int offset, int value)
    {
        using var wave = Mutate(offset, value);
        Assert.Equal("file_invalid", Assert.Throws<WaveFailure>(() => WaveReader.Open(wave)).Code);
    }

    [Theory]
    [InlineData(double.NaN, "file_invalid", null)]
    [InlineData(double.PositiveInfinity, "file_invalid", null)]
    [InlineData(double.NegativeInfinity, "file_invalid", null)]
    [InlineData(1000.0000000000001, "file_unsupported", "level")]
    [InlineData(double.MaxValue, "file_unsupported", "level")]
    public void RejectsSamplesOutsideSupportedFiniteRange(double sample, string code, string? reason)
    {
        using var wave = WaveFixture.Create(3, 64, 1, 48000, false, [sample]);
        var reader = WaveReader.Open(wave);
        var error = Assert.Throws<WaveFailure>(() => reader.ReadFrames(new double[1]));
        Assert.Equal(code, error.Code);
        Assert.Equal(reason, error.Reason);
    }

    [Theory]
    [InlineData(16, 38, "file_invalid")]
    [InlineData(36, 20, "file_invalid")]
    [InlineData(36, 25, "file_invalid")]
    [InlineData(38, 0, "file_invalid")]
    [InlineData(38, 33, "file_invalid")]
    [InlineData(44, 9, "file_unsupported")]
    [InlineData(38, 15, "file_unsupported")]
    public void RejectsBrokenExtensibleDescriptors(int offset, int value, string code)
    {
        using var input = WaveFixture.Create(3, 32, 1, 48000, true, [0.25]);
        byte[] bytes = input.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), (ushort)value);
        using var wave = new MemoryStream(bytes);
        Assert.Equal(code, Assert.Throws<WaveFailure>(() => WaveReader.Open(wave)).Code);
    }

    [Fact]
    public void RejectsInconsistentByteRateEvenWhenBlockAlignmentIsCorrect()
    {
        using var wave = Mutate(28, 48000);
        Assert.Equal("file_invalid", Assert.Throws<WaveFailure>(() => WaveReader.Open(wave)).Code);
    }

    private static MemoryStream Mutate(int offset, int value)
    {
        using var wave = WaveFixture.Create(1, 16, 1, 48000, false, [0.5]);
        byte[] bytes = wave.ToArray();
        if (offset is 20 or 22 or 32 or 34)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), (ushort)value);
        else
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
        return new MemoryStream(bytes);
    }
}
