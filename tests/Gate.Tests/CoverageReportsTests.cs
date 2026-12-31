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

    [Fact]
    public void ALineWithoutBranchesRetainsItsLineCountWithoutBranchAttributes()
    {
        var data = new CoverageData();
        data.Add("src/Probe/Probe.cs", 1, "", false);
        XElement line = Assert.Single(data.ToImport().Descendants("lineToCover"));
        Assert.Equal("false", (string?)line.Attribute("covered"));
        Assert.Null(line.Attribute("branchesToCover"));
        Assert.Null(line.Attribute("coveredBranches"));
    }

    [Theory]
    [InlineData("empty", "empty: no modules")]
    [InlineData("shape", "empty: no modules")]
    [InlineData("no-modules", "empty: no modules")]
    [InlineData("summary", "incomplete: missing summary")]
    [InlineData("branches", "incomplete: point counts")]
    [InlineData("visited-sequence", "incomplete: point counts")]
    [InlineData("visited-branch", "incomplete: point counts")]
    [InlineData("no-name", "incomplete: no module name")]
    [InlineData("test", "misassigned: module P")]
    [InlineData("no-source", "misassigned: module P")]
    [InlineData("wrong-source", "misassigned: P ->")]
    [InlineData("no-points", "incomplete: module P has no sequence points")]
    [InlineData("empty-product-module", "incomplete: module P has no sequence points")]
    [InlineData("no-method", "incomplete: branch without method")]
    [InlineData("orphan-point", "incomplete: branch without method")]
    [InlineData("missing-attribute", "incomplete: missing offset")]
    [InlineData("fileid", "misassigned: unknown file ID")]
    [InlineData("line-zero", "misassigned: invalid source coordinate")]
    [InlineData("line-large", "misassigned: invalid source coordinate")]
    [InlineData("line-null", "misassigned: invalid source coordinate")]
    [InlineData("visit-negative", "incomplete: invalid visit count")]
    [InlineData("visit-null", "incomplete: invalid visit count")]
    [InlineData("outside", "misassigned: source outside checkout")]
    [InlineData("", "")]
    public void OpenCoverValidatesTheInventoryAndCountersIndependently(string fault, string diagnostic)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            const string source = "src/P/Code.cs";
            const string checkout = "c:\\work\\repo\\";
            string path = Path.Combine(root.FullName, source);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "code\n");
            var xml = XElement.Parse("""
                <CoverageSession><Summary numSequencePoints="1" numBranchPoints="1" visitedSequencePoints="1" visitedBranchPoints="0" />
                <Modules><Module><ModuleName>P</ModuleName><Files><File uid="1" fullPath="C:\WORK\REPO\src\P\Code.cs" /></Files>
                <Classes><Class><Methods><Method><Name>Probe</Name><SequencePoints><SequencePoint vc="1" sl="1" fileid="1" />
                </SequencePoints><BranchPoints><BranchPoint vc="0" sl="1" fileid="1" offset="1" path="0" ordinal="0" />
                </BranchPoints></Method></Methods></Class></Classes></Module></Modules></CoverageSession>
                """);
            XElement Element(string name) => xml.Descendants(name).Single();
            void Attr(string name, string key, object? value) => Element(name).SetAttributeValue(key, value);
            switch (fault)
            {
                case "empty": Element("Module").Remove(); break;
                case "shape": xml.Name = "Other"; break;
                case "no-modules": Element("Modules").Remove(); break;
                case "summary": Element("Summary").Remove(); break;
                case "branches": Attr("Summary", "numBranchPoints", 0); break;
                case "visited-sequence": Attr("Summary", "visitedSequencePoints", 0); break;
                case "visited-branch": Attr("Summary", "visitedBranchPoints", 1); break;
                case "no-name": Element("ModuleName").Remove(); break;
                case "wrong-source": Attr("File", "fullPath", "C:/Work/Repo/src/Other.cs"); break;
                case "no-points":
                    Element("SequencePoint").Remove();
                    Attr("Summary", "numSequencePoints", 0);
                    Attr("Summary", "visitedSequencePoints", 0);
                    break;
                case "empty-product-module":
                    Element("Files").RemoveNodes();
                    Element("Classes").RemoveNodes();
                    Attr("Summary", "numSequencePoints", 0);
                    Attr("Summary", "visitedSequencePoints", 0);
                    Attr("Summary", "numBranchPoints", 0);
                    break;
                case "no-method": Element("Name").Remove(); break;
                case "orphan-point":
                    var point = Element("BranchPoint");
                    point.Remove();
                    Element("Module").Add(point);
                    break;
                case "missing-attribute": Attr("BranchPoint", "offset", null); break;
                case "fileid": Attr("SequencePoint", "fileid", 2); break;
                case "line-zero": Attr("SequencePoint", "sl", 0); break;
                case "line-large": Attr("SequencePoint", "sl", 2); break;
                case "line-null": Attr("SequencePoint", "sl", null); break;
                case "visit-negative": Attr("SequencePoint", "vc", -1); break;
                case "visit-null": Attr("SequencePoint", "vc", null); break;
                case "outside": Attr("File", "fullPath", "C:/Work/Repo-backup/src/P/Code.cs"); break;
            }
            string report = Path.Combine(root.FullName, "report.xml");
            xml.Save(report);
            GateProject[] inventory = [new("src/P/P.csproj", fault == "no-source" ? [] : [source], fault == "test", false)];
            var data = new CoverageData();
            void Read() => CoverageReports.Read(report, checkout, inventory, data, root.FullName);
            if (diagnostic.Length == 0)
            {
                Read();
                var merged = new CoverageData();
                merged.Merge(data);
                Assert.Equal(new Counts(1, 0, 1, 1), merged.Count());
            }
            else
            {
                Assert.Contains(diagnostic, Assert.Throws<InvalidDataException>(Read).Message);
            }
        }
        finally { root.Delete(recursive: true); }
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
