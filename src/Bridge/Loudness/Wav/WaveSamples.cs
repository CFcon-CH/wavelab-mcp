using System.Buffers.Binary;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Bridge.Loudness.Wav;

internal static class WaveSamples
{
    public static void Decode(ReadOnlySpan<byte> bytes, Span<double> samples, SampleFormat encoding)
    {
        switch (encoding)
        {
            case SampleFormat.Pcm16:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes[(2 * i)..]) / 32768.0;
                break;
            case SampleFormat.Pcm24:
                for (int i = 0; i < samples.Length; i++)
                {
                    int offset = 3 * i;
                    int code = (bytes[offset] << 8) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 24);
                    samples[i] = code / 2147483648.0;
                }
                break;
            case SampleFormat.Pcm32:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes[(4 * i)..]) / 2147483648.0;
                break;
            case SampleFormat.Float32:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = Validate(BinaryPrimitives.ReadSingleLittleEndian(bytes[(4 * i)..]));
                break;
            default: // Float64 is the only remaining encoding parsed by WaveFormat.
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = Validate(BinaryPrimitives.ReadDoubleLittleEndian(bytes[(8 * i)..]));
                break;
        }
    }

    private static double Validate(double sample)
    {
        if (!double.IsFinite(sample))
            throw WaveFailure.Invalid();
        if (Math.Abs(sample) > 1000)
            throw WaveFailure.Unsupported("level");
        return sample;
    }
}
