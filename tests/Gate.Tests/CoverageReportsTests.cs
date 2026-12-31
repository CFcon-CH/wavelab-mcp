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

    [Theory]
    [InlineData("", "")]
    [InlineData("report-missing", "coverage report missing")]
    [InlineData("report-empty", "coverage report empty")]
    [InlineData("report-incomplete", "coverage report incomplete")]
    [InlineData("report-misassigned", "coverage report misassigned")]
    public void ValidatesOpenCoverAndRefusesEachAlteredReport(string control, string diagnostic)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "src/P"));
            const string Source = "src/P/Code.cs";
            File.WriteAllText(Path.Combine(root.FullName, Source), "code\ncode\n");
            var files = new XElement("Files", new XElement("File", new XAttribute("uid", 1),
                new XAttribute("fullPath", "/runner/repo/" + Source)));
            string report = Path.Combine(root.FullName, "coverage.opencover.xml");
            var xml = XElement.Parse("""
                <CoverageSession><Summary numSequencePoints="2" numBranchPoints="1" visitedSequencePoints="2" visitedBranchPoints="0" />
                <Modules><Module><ModuleName>P</ModuleName>
                <Classes><Class><Methods><Method><Name>System.Void P::F()</Name><SequencePoints>
                <SequencePoint vc="1" sl="1" fileid="1" /><SequencePoint vc="2" sl="2" fileid="1" />
                </SequencePoints><BranchPoints><BranchPoint offset="1" path="1" ordinal="1" vc="0" sl="2" fileid="1" />
                </BranchPoints></Method></Methods></Class></Classes>
                </Module></Modules></CoverageSession>
                """);
            xml.Descendants("Module").Single().Add(files);
            xml.Save(report);
            var actual = new CoverageData();
            var inventory = new[] { new GateProject("src/P/P.csproj", [Source], false, false) };
            var input = Controls.Report(control, report);
            if (control.Length == 0)
            {
                CoverageReports.Read(input, "/runner/repo", inventory, actual, root.FullName);
                Assert.Equal(new Counts(2, 0, 1, 1), actual.Count());
            }
            else
            {
                var refusal = Assert.Throws<InvalidDataException>(() =>
                    CoverageReports.Read(input, "/runner/repo", inventory, actual, root.FullName));
                Assert.StartsWith(diagnostic, refusal.Message);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
