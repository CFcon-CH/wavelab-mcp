using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class SonarAnalysisTests
{
    [Fact]
    public void RejectsMissingBranchCounter()
    {
        var metrics = new Dictionary<string, int> { ["lines_to_cover"] = 3, ["uncovered_lines"] = 0 };
        Assert.Throws<InvalidDataException>(() => SonarAnalysis.ReadCounts(metrics, ""));
    }

    [Fact]
    public void MissingNewCodeMeasuresRepresentAnEmptyScope()
    {
        var metrics = new Dictionary<string, int> { ["lines_to_cover"] = 5232, ["conditions_to_cover"] = 1856 };
        Assert.Equal(new Counts(0, 0, 0, 0), SonarAnalysis.ReadCounts(metrics, "new_"));
    }

    [Fact]
    public void ReadsNewCodeSeparatelyFromOverall()
    {
        var metrics = new Dictionary<string, int>
        {
            ["new_lines_to_cover"] = 3, ["new_uncovered_lines"] = 0,
            ["new_conditions_to_cover"] = 2, ["new_uncovered_conditions"] = 0,
        };
        Assert.Equal(new Counts(3, 0, 2, 0), SonarAnalysis.ReadCounts(metrics, "new_"));
    }
}
