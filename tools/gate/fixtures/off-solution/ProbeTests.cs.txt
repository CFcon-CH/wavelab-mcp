namespace WaveLab.Probe.Tests;

public sealed class ProbeTests
{
    [Fact]
    public void IncrementsValue() => Assert.Equal(8, Probe.Increment(7));
}
