namespace WaveLab.Mcp.Bridge.Tests.Loudness.Signals;

internal static class WaveFixture
{
    public static MemoryStream Create(
        int encoding, int bits, int channels, int rate, bool extended, double[] samples)
    {
        var wave = new MemoryStream();
        using var writer = new BinaryWriter(wave, System.Text.Encoding.ASCII, leaveOpen: true);
        int bytes = bits / 8;
        int dataLength = bytes * samples.Length;
        Header(writer, encoding, bits, channels, rate, extended, dataLength);
        foreach (double sample in samples)
        {
            if (encoding == 3)
            {
                if (bits == 32)
                    writer.Write((float)sample);
                else
                    writer.Write(sample);
            }
            else
            {
                long code = Math.Clamp((long)(sample * (1L << (bits - 1))),
                    -(1L << (bits - 1)), (1L << (bits - 1)) - 1);
                for (int i = 0; i < bytes; i++)
                    writer.Write((byte)(code >> (8 * i)));
            }
        }
        if ((dataLength & 1) != 0)
            writer.Write((byte)0);
        wave.Position = 0;
        return wave;
    }

    public static void Header(BinaryWriter writer, int encoding, int bits, int channels,
        int rate, bool extended, int dataLength)
    {
        int formatLength = extended ? 40 : 16;
        int alignment = channels * (bits / 8);
        writer.Write("RIFF"u8);
        writer.Write(20 + formatLength + dataLength + (dataLength & 1));
        writer.Write("WAVEfmt "u8);
        writer.Write(formatLength);
        writer.Write((ushort)(extended ? 0xfffe : encoding));
        writer.Write((ushort)channels);
        writer.Write(rate);
        writer.Write(rate * alignment);
        writer.Write((ushort)alignment);
        writer.Write((ushort)bits);
        if (extended)
        {
            writer.Write((ushort)22);
            writer.Write((ushort)bits);
            writer.Write(channels == 1 ? 4 : 3);
            writer.Write(new Guid(encoding, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71).ToByteArray());
        }
        writer.Write("data"u8);
        writer.Write(dataLength);
    }
}
