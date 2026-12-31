using System.Buffers.Binary;

namespace WaveLab.Mcp.Bridge.Loudness.Wav;

internal enum SampleEncoding { Pcm16, Pcm24, Pcm32, Float32, Float64 }

internal readonly record struct WaveFormat(int SampleRate, int Channels, int FrameBytes, SampleEncoding Encoding)
{
    public static WaveFormat Parse(ReadOnlySpan<byte> bytes, uint size)
    {
        ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]);
        uint rate = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        uint byteRate = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
        int align = BinaryPrimitives.ReadUInt16LittleEndian(bytes[12..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[14..]);
        if (tag == 0xfffe)
            tag = ExtendedTag(bytes, size, bits);

        var encoding = (tag, bits) switch
        {
            (1, 16) => SampleEncoding.Pcm16,
            (1, 24) => SampleEncoding.Pcm24,
            (1, 32) => SampleEncoding.Pcm32,
            (3, 32) => SampleEncoding.Float32,
            (3, 64) => SampleEncoding.Float64,
            _ => throw WaveFailure.Unsupported("encoding"),
        };
        if (channels is not (1 or 2))
            throw WaveFailure.Unsupported("channels");
        if (rate is not (44100 or 48000 or 88200 or 96000 or 176400 or 192000))
            throw WaveFailure.Unsupported("sample_rate");
        if (align != channels * (bits / 8) || byteRate != rate * align)
            throw WaveFailure.Invalid();
        return new((int)rate, channels, align, encoding);
    }

    private static ushort ExtendedTag(ReadOnlySpan<byte> bytes, uint size, int bits)
    {
        if (size < 40)
            throw WaveFailure.Invalid();
        uint extension = BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]);
        if (extension < 22 || extension + 18 > size)
            throw WaveFailure.Invalid();
        int validBits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[18..]);
        if (validBits < 1 || validBits > bits)
            throw WaveFailure.Invalid();
        var subtype = new Guid(bytes[24..40]);
        if (subtype == new Guid("00000001-0000-0010-8000-00aa00389b71"))
            return 1; // Valid PCM bits are left-aligned in the container.
        if (subtype != new Guid("00000003-0000-0010-8000-00aa00389b71") || validBits != bits)
            throw WaveFailure.Unsupported("encoding");
        return 3;
    }
}
