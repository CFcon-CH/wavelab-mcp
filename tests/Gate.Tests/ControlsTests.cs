using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class ControlsTests
{
    [Theory]
    [InlineData("control/s0a-report-empty", "report-empty")]
    [InlineData("control/s0a-off-solution", "off-solution")]
    [InlineData("feat/s0a-toolchain", "")]
    public void BranchSelectsOnlyNamedControls(string branch, string expected) =>
        Assert.Equal(expected, Controls.Select(branch));
}
