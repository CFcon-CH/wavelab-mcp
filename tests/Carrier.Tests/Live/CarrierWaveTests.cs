using System.Buffers.Binary;
using WaveLab.Mcp.Carrier.Live;
using static WaveLab.Mcp.Carrier.Tests.Fixtures.CarrierFixtures;

namespace WaveLab.Mcp.Carrier.Tests.Live;

public sealed class CarrierWaveTests
{
    [Fact]
    public void WritesTheFixedTemplateWithTheSignsOfThePattern()
    {
        var wave = CarrierWave.Create();
        Assert.Equal(128, wave.Signs.Count);
        Assert.All(wave.Signs, sign => Assert.Equal(1, Math.Abs(sign)));

        byte[] samples = new byte[96000];
        for (int i = 0; i < 48000; i++)
            BinaryPrimitives.WriteInt16LittleEndian(samples.AsSpan(i * 2), (short)(1000 * wave.Signs[i % 128]));
        byte[] file = wave.ToBytes();
        Assert.Equal(BuildRiff(Chunk("fmt ", Format()), Chunk("data", samples)), file);
        Assert.Equal(file, wave.ToBytes());
    }

    [Fact]
    public void EachOrderGetsAnotherPatternWithBothSigns()
    {
        var first = CarrierWave.Create();
        Assert.NotEqual(first.Signs, CarrierWave.Create().Signs);
        Assert.Contains(1, first.Signs);
        Assert.Contains(-1, first.Signs);
    }
}
