using System.Buffers.Binary;
using System.Security.Cryptography;

namespace WaveLab.Mcp.Carrier.Live;

/// <summary>
/// The input file of one order: one second of PCM, mono, 48 kHz, 16 bit. A random value sets only the signs of the samples, so the
/// script recognises the file without knowing how WaveLab scales samples.
/// </summary>
public sealed class CarrierWave
{
    private const int RandomBytes = 16;
    private const int Samples = 48000;
    private const short Level = 1000;
    private readonly int[] signs;

    private CarrierWave(byte[] random) =>
        signs = [.. Enumerable.Range(0, random.Length * 8).Select(bit => (random[bit / 8] >> (bit % 8) & 1) * 2 - 1)];

    /// <summary>+1 or -1 for each of the first samples, starting at sample 0. The file repeats this pattern.</summary>
    public IReadOnlyList<int> Signs => signs;

    // RIFF size 96036, format chunk, data size 96000.
    private static ReadOnlySpan<byte> Header =>
    [
        (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0x24, 0x77, 1, 0, (byte)'W', (byte)'A', (byte)'V', (byte)'E',
        (byte)'f', (byte)'m', (byte)'t', (byte)' ', 16, 0, 0, 0, 1, 0, 1, 0, 128, 187, 0, 0, 0, 119, 1, 0, 2, 0, 16, 0,
        (byte)'d', (byte)'a', (byte)'t', (byte)'a', 0, 0x77, 1, 0,
    ];

    public static CarrierWave Create() => new(RandomNumberGenerator.GetBytes(RandomBytes));

    public byte[] ToBytes()
    {
        byte[] file = new byte[Header.Length + Samples * sizeof(short)];
        Header.CopyTo(file);
        for (int i = 0; i < Samples; i++)
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(Header.Length + i * sizeof(short)), (short)(signs[i % signs.Length] * Level));
        return file;
    }
}
