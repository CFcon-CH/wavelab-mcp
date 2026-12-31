using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class ControlsTests
{
    [Theory]
    [InlineData("control/s0a-report-empty", "report-empty")]
    [InlineData("control/s0a-off-solution", "off-solution")]
    [InlineData("control/s0a-unknown", "")]
    [InlineData("feat/s0a-toolchain", "")]
    public void BranchSelectsOnlyNamedControls(string branch, string expected) =>
        Assert.Equal(expected, Controls.Select(branch));

    [Fact]
    public void DirectReportCallRejectsUnknownMutations() => Assert.Contains("unknown report control",
        Assert.Throws<InvalidDataException>(() => Controls.Report("report-unknown", "report.xml")).Message);
}
