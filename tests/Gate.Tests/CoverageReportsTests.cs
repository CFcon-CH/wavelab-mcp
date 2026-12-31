using System.Xml.Linq;
using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class CoverageReportsTests
{
    [Fact]
    public void BranchSlotsAreMergedByIdentityNotByBestTotal()
    {
        var coverage = new CoverageData();
        coverage.Add("src/P/Code.cs", 5, "condition:true", false);
        coverage.Add("src/P/Code.cs", 5, "condition:false", true);
        coverage.Add("src/P/Code.cs", 5, "condition:true", true);
        coverage.Add("src/P/Code.cs", 5, "condition:false", false);
        coverage.Add("src/P/Code.cs", 5, "", true);
        Assert.Equal(new Counts(1, 0, 2, 0), coverage.Count());
    }

    [Fact]
    public void UncoveredBranchIsNotHiddenByACoveredLine()
    {
        var coverage = new CoverageData();
        coverage.Add("src/P/Code.cs", 5, "", true);
        coverage.Add("src/P/Code.cs", 5, "condition:true", false);
        Assert.Equal(new Counts(1, 0, 1, 1), coverage.Count());
        XElement line = Assert.Single(coverage.ToImport().Descendants("lineToCover"));
        Assert.Equal("1", (string?)line.Attribute("branchesToCover"));
        Assert.Equal("0", (string?)line.Attribute("coveredBranches"));
    }
}
