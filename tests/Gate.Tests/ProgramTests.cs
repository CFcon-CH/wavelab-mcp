using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class ProgramTests
{
    [Fact]
    public void UnknownCommandDoesNotSucceed()
    {
        using var output = new StringWriter();
        Assert.Equal(1, Entry.Run(["typo"], output));
        Assert.StartsWith("usage:", output.ToString());
    }
}
