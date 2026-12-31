using System.Buffers.Binary;
using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Loudness.Wav;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Wav;

public sealed class WaveHeaderMutationTests
{
    [Theory]
    [InlineData(1024)]
    [InlineData(1025)]
    public void ChunkLimitIncludesFormatAndData(int chunks)
    {
        using var original = WaveFixture.Create(1, 16, 1, 48000, false, [0.5]);
        byte[] bytes = original.ToArray();
        using var wave = new MemoryStream();
        using var writer = new BinaryWriter(wave);
        writer.Write(bytes.AsSpan(0, 4));
        writer.Write(bytes.Length - 8 + (chunks - 2) * 10);
        writer.Write("WAVE"u8);
        for (int i = 2; i < chunks; i++)
        {
            writer.Write("JUNK"u8);
            writer.Write(1);
            writer.Write((ushort)0);
        }
        writer.Write(bytes.AsSpan(12));
        wave.Position = 0;
        if (chunks == 1024)
        {
            var result = LoudnessMeter.Measure(wave);
            Assert.Equal(20 * Math.Log10(0.5), result.TruePeak.Value);
        }
        else
        {
            var error = Assert.Throws<WaveFailure>(() => LoudnessMeter.Measure(wave));
            Assert.Equal("file_unsupported", error.Code);
            Assert.Equal("container", error.Reason);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsAnAdditionalDataChunkOrAnIncompleteChunkHeader(bool fullHeader)
    {
        using var original = WaveFixture.Create(1, 16, 1, 48000, false, [0.5]);
        byte[] bytes = original.ToArray();
        int more = fullHeader ? 10 : 1;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length + more - 8);
        using var wave = new MemoryStream();
        wave.Write(bytes);
        wave.Write(bytes.AsSpan(36, more));
        wave.Position = 0;
        Assert.Equal("file_invalid", Assert.Throws<WaveFailure>(() => WaveReader.Open(wave)).Code);
    }

    [Fact]
    public void RejectsOneHundredThousandRandomizedStructurallyInvalidHeaders()
    {
        using var original = WaveFixture.Create(1, 16, 1, 48000, false, [0.5]);
        byte[] valid = original.ToArray();
        var random = new Random(37);
        for (int i = 0; i < 100_000; i++)
        {
            byte[] damaged = (byte[])valid.Clone();
            int first = random.Next(12, 36);
            damaged[first] ^= (byte)random.Next(1, 256);
            // Independent witness: every data length exceeds every possible remaining byte count.
            BinaryPrimitives.WriteInt32LittleEndian(damaged.AsSpan(40), random.Next(64, int.MaxValue));
            using var wave = new MemoryStream(damaged);
            try
            {
                LoudnessMeter.Measure(wave);
                Assert.Fail($"Invalid mutation accepted at iteration {i}.");
            }
            catch (WaveFailure)
            {
                // A mutated format may be refused before the invalid size is reached.
            }
        }
    }
}
