using System.Text.Json;
using System.Xml.Linq;
using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

[CollectionDefinition("Process working directory", DisableParallelization = true)]
public sealed class ProcessWorkingDirectory { }

[Collection("Process working directory")]
public sealed class ProgramTests
{
    private const string Source = "src/Probe/Probe.cs";
    private const string Probe = "src/Probe/Probe.csproj";
    private const string Test = "tests/Probe.Tests/Probe.Tests.csproj";
    private static readonly string[] Runners = ["ubuntu-24.04", "macos-15", "windows-2025"];

    [Fact]
    public void UnknownCommandDoesNotSucceed()
    {
        using var output = new StringWriter();
        Assert.Equal(1, Entry.Run(["typo"], output));
        Assert.StartsWith("usage:", output.ToString());
        Assert.Equal(1, Entry.Main(["typo"]));
    }

    [Fact]
    public void ScanBuildAndCollectionUseDifferentWarningPolicies()
    {
        var calls = new List<string[]>();
        var project = new GateProject(Probe, [Source], false, false);
        Assert.Equal(new[] { Probe }, Entry.Build([project], scan: true, calls.Add));
        Assert.Equal(new[] { "restore", Probe, "--locked-mode" }, calls[0]);
        Assert.DoesNotContain("-warnaserror", calls[1]);
        calls.Clear();
        Entry.Build([project], scan: false, calls.Add);
        Assert.Contains("-warnaserror", calls[1]);
    }

    [Theory]
    [InlineData(1, 1, "")]
    [InlineData(1, 0, "not all tests")]
    [InlineData(0, 0, "not all tests")]
    public void CollectionRecordsOnlyProjectsAndTestsActuallySelected(int total, int passed, string refusal)
    {
        using var checkout = new Checkout();
        var inventory = ProjectInventory.Discover([Probe, Source, Test, "tests/Probe.Tests/Tests.cs", "src/Windows/Windows.csproj"]);
        string raw = Path.GetFullPath("raw");
        var commands = new List<string>();
        void Run() => Entry.CollectForRunner(raw, "fixture", "ubuntu-24.04", inventory, args =>
        {
            commands.Add(args[0] + " " + args[1]);
            if (args[0] == "test")
            {
                Assert.Contains("-p:CoverletOutputFormat=opencover", args);
                WriteTrx(Path.Combine(args[Array.IndexOf(args, "--results-directory") + 1], "tests.trx"), total, passed);
            }
        });
        if (refusal.Length == 0)
        {
            Run();
            var receipt = JsonSerializer.Deserialize<RunnerReceipt>(File.ReadAllText(Path.Combine(raw, "receipt.json")))!;
            Assert.Equal(new[] { Probe, Test }, receipt.Built);
            Assert.Equal(new[] { Test }, receipt.Tested);
            Assert.Equal(new[] { $"restore {Probe}", $"build {Probe}", $"restore {Test}", $"build {Test}", $"test {Test}" }, commands);
        }
        else
        {
            Assert.Contains(refusal, Assert.Throws<InvalidDataException>(Run).Message);
            Assert.False(File.Exists(Path.Combine(raw, "receipt.json")));
        }
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("branch", "0/1 missed lines; 1/2 missed conditions")]
    [InlineData("line", "1/1 missed lines; 0/2 missed conditions")]
    [InlineData("receipt", "runner receipt misassigned or incomplete")]
    [InlineData("runner", "runner receipt misassigned or incomplete")]
    [InlineData("built", "runner receipt misassigned or incomplete")]
    [InlineData("tested", "runner receipt misassigned or incomplete")]
    [InlineData("inventory", "source inventory differs")]
    [InlineData("no-tests", "0/0 missed lines; 0/0 missed conditions")]
    public void ReconciliationWritesEvidenceAndDoesNotHideMissingCoverage(string fault, string refusal)
    {
        using var checkout = new Checkout();
        bool noTests = fault == "no-tests";
        if (!noTests)
            checkout.AddProjects(fault == "inventory");
        string revision = checkout.Commit();
        foreach (string runner in Runners)
        {
            string folder = $"input/gate-raw-{runner}";
            Directory.CreateDirectory(folder);
            string[] built = noTests || fault == "built" ? [] : [Probe, Test];
            string[] tested = noTests || fault == "tested" ? [] : [Test];
            var receipt = new RunnerReceipt(fault == "receipt" ? "other" : revision, fault == "runner" ? "other" : runner,
                Directory.GetCurrentDirectory(), built, tested);
            File.WriteAllText(Path.Combine(folder, "receipt.json"), JsonSerializer.Serialize(receipt));
            if (!noTests)
            {
                folder = Path.Combine(folder, "Probe.Tests");
                Directory.CreateDirectory(folder);
                WriteTrx(Path.Combine(folder, "tests.trx"), 1, 1);
                WriteReport(Path.Combine(folder, "coverage.opencover.xml"), fault);
            }
        }
        using var output = new StringWriter();
        int status = Entry.Run(["verify", "input", "evidence"], output);
        if (refusal.Length == 0)
        {
            Assert.Equal(0, status);
            using var evidence = JsonDocument.Parse(File.ReadAllText("evidence/raw-counters.json"));
            Assert.Equal(revision, evidence.RootElement.GetProperty("revision").GetString());
            Assert.Equal(2, evidence.RootElement.GetProperty("counts").GetProperty("Branches").GetInt32());
            Assert.Single(XDocument.Load("evidence/coverage.xml").Descendants("lineToCover"));
        }
        else
        {
            Assert.Equal(1, status);
            Assert.Contains(refusal, output.ToString());
        }
    }

    [Fact]
    public void CliRefusesWrongOrDirtyCheckoutAndDoesNotRunSonarWithoutToken()
    {
        using var checkout = new Checkout();
        checkout.AddProjects();
        string revision = checkout.Commit();
        using var output = new StringWriter();
        Assert.Equal(1, Entry.Run(["sonar", "evidence"], output));
        Assert.Contains("SONAR_TOKEN unavailable", output.ToString());
        Environment.SetEnvironmentVariable("GATE_REVISION", "other");
        Assert.Throws<InvalidDataException>(Entry.Revision);
        Environment.SetEnvironmentVariable("GATE_REVISION", revision);
        File.AppendAllText(Source, "// uncommitted edit\n");
        Assert.Contains("changes to tracked inputs", Assert.Throws<InvalidDataException>(Entry.Revision).Message);
    }

    [Fact]
    public void EmptyCheckoutStillProducesAnInventoryReceiptAndRejectsUnknownRunner()
    {
        using var checkout = new Checkout();
        checkout.Commit();
        Environment.SetEnvironmentVariable("GATE_RUNNER", "windows-2025");
        using var output = new StringWriter();
        Assert.Equal(0, Entry.Run(["collect", "raw"], output));
        Assert.True(File.Exists("raw/receipt.json"));
        Environment.SetEnvironmentVariable("GATE_RUNNER", "other");
        Assert.Equal(1, Entry.Run(["collect", "other"], output));
        Assert.Contains("unknown runner", output.ToString());
    }

    private static void WriteTrx(string path, int total, int passed) =>
        new XElement("TestRun", new XElement("Counters", new XAttribute("total", total), new XAttribute("passed", passed))).Save(path);

    private static void WriteReport(string path, string fault)
    {
        var report = XElement.Parse("""
            <CoverageSession><Summary numSequencePoints="1" numBranchPoints="2" />
            <Modules><Module><ModuleName>Probe</ModuleName><Files><File uid="1" /></Files>
            <Classes><Class><Methods><Method><Name>System.Int32 Probe::Value()</Name>
            <SequencePoints><SequencePoint sl="1" fileid="1" /></SequencePoints>
            <BranchPoints><BranchPoint offset="1" path="0" ordinal="0" sl="1" fileid="1" vc="1" />
            <BranchPoint offset="1" path="1" ordinal="1" sl="1" fileid="1" /></BranchPoints>
            </Method></Methods></Class></Classes></Module></Modules></CoverageSession>
            """);
        report.Descendants("File").Single().SetAttributeValue("fullPath", Path.GetFullPath(Source));
        int lineHit = fault == "line" ? 0 : 1;
        int branchHit = fault == "branch" ? 0 : 1;
        report.Descendants("SequencePoint").Single().SetAttributeValue("vc", lineHit);
        report.Descendants("BranchPoint").Last().SetAttributeValue("vc", branchHit);
        var summary = report.Element("Summary")!;
        summary.SetAttributeValue("visitedSequencePoints", lineHit);
        summary.SetAttributeValue("visitedBranchPoints", 1 + branchHit);
        report.Save(path);
    }

    private sealed class Checkout : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
        private readonly string prior = Directory.GetCurrentDirectory();
        private readonly Dictionary<string, string?> env = new[] { "GATE_REVISION", "GATE_RUNNER", "GATE_HEAD_REF", "SONAR_TOKEN" }
            .ToDictionary(key => key, Environment.GetEnvironmentVariable);

        public Checkout()
        {
            Directory.SetCurrentDirectory(directory.FullName);
            foreach (string key in env.Keys)
                Environment.SetEnvironmentVariable(key, null);
            Git("init", "-q");
        }

        public void AddProjects(bool secondSource = false)
        {
            Directory.CreateDirectory("src/Probe");
            Directory.CreateDirectory("tests/Probe.Tests");
            File.WriteAllText(Source, "class Probe { static int Value() => 1; }\n");
            if (secondSource)
                File.WriteAllText("src/Probe/Unaccounted.cs", "class Unaccounted { }\n");
            File.WriteAllText(Probe, "<Project />\n");
            File.WriteAllText("tests/Probe.Tests/Tests.cs", "class Tests { }\n");
            File.WriteAllText(Test, "<Project><ItemGroup><ProjectReference Include=\"../../src/Probe/Probe.csproj\" /></ItemGroup></Project>\n");
        }

        public string Commit()
        {
            Git("add", "--all");
            Git("-c", "user.name=Gate Fixture", "-c", "user.email=gate@example.test", "-c", "commit.gpgsign=false",
                "-c", "core.hooksPath=.git/fixture-hooks", "commit", "-q", "--allow-empty", "-m", "fixture");
            string revision = Git("rev-parse", "HEAD").Trim();
            Environment.SetEnvironmentVariable("GATE_REVISION", revision);
            return revision;
        }

        public void Dispose()
        {
            Directory.SetCurrentDirectory(prior);
            foreach (var (key, value) in env)
                Environment.SetEnvironmentVariable(key, value);
            directory.Delete(recursive: true);
        }

        private static string Git(params string[] args) => ExternalCalls.Run("git", args);
    }
}
