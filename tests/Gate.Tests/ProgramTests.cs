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
    private const string Test = "tests/Contracts.Tests/Contracts.Tests.csproj";
    private const string Empty = "src/Empty/Empty.csproj";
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
        var inventory = ProjectInventory.Discover([Probe, Source, Test, "tests/Contracts.Tests/Tests.cs", "src/Windows/Windows.csproj"]);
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
    [InlineData("null-receipt", "missing runner receipt")]
    [InlineData("runner", "runner receipt misassigned or incomplete")]
    [InlineData("built", "runner receipt misassigned or incomplete")]
    [InlineData("tested", "runner receipt misassigned or incomplete")]
    [InlineData("inventory", "source inventory differs")]
    [InlineData("foreign-source", "coverage report misassigned: Probe -> src/Probe/Foreign.cs")]
    [InlineData("declarations", "")]
    [InlineData("omitted-code", "source inventory differs for ubuntu-24.04")]
    [InlineData("suppression", "src/Probe/Probe.cs:2:")]
    [InlineData("suppression-string", "")]
    [InlineData("missing-report", "coverage report missing")]
    [InlineData("no-reference", "ProjectReference has no path")]
    [InlineData("no-tests", "0/0 missed lines; 0/0 missed conditions")]
    public void ReconciliationWritesEvidenceAndDoesNotHideMissingCoverage(string fault, string refusal)
    {
        using var checkout = new Checkout();
        bool noTests = fault == "no-tests";
        if (!noTests)
            Checkout.AddProjects(fault == "inventory");
        if (fault == "declarations")
        {
            foreach (var (name, source, _) in Declarations)
                File.WriteAllText($"src/Probe/{name}.cs", source);
        }
        if (fault == "omitted-code")
        {
            File.WriteAllText("src/Probe/MissingClass.cs", "class MissingClass { int Run() => 1; }");
            File.WriteAllText("src/Probe/MissingInterface.cs", "interface MissingInterface { int Run() => 1; }");
        }
        if (fault == "suppression")
            File.AppendAllText(Source, "// NOSONAR\n");
        if (fault == "suppression-string")
        {
            File.AppendAllText(Source, SourcePolicyTests.InertMarkers);
            File.AppendAllText("tests/Contracts.Tests/Tests.cs", "// NOSONAR\n");
        }
        Directory.CreateDirectory("src/Empty");
        File.WriteAllText(Empty, "<Project />\n");
        if (fault == "no-reference")
            File.WriteAllText(Test, "<Project><ItemGroup><ProjectReference /></ItemGroup></Project>\n");
        string revision = Checkout.Commit();
        AddReports(revision, fault);
        using var output = new StringWriter();
        int status = Entry.Run(["verify", "input", "evidence"], output);
        if (refusal.Length == 0)
            CheckEvidence(revision, fault, status);
        else
        {
            Assert.Equal(1, status);
            Assert.Contains(refusal, output.ToString());
            if (fault == "omitted-code")
            {
                Assert.Contains("src/Probe/MissingClass.cs", output.ToString());
                Assert.Contains("src/Probe/MissingInterface.cs", output.ToString());
            }
        }
    }

    [Theory]
    [MemberData(nameof(SourcePolicyTests.UnprovenSources), MemberType = typeof(SourcePolicyTests))]
    public void MissingSourceNeedsAProof(string source) => VerifySource("Extra.cs", source,
        "source inventory differs for ubuntu-24.04; unproven: src/Probe/Extra.cs");

    [Theory]
    [MemberData(nameof(SourcePolicyTests.Suppressions), MemberType = typeof(SourcePolicyTests))]
    public void RejectsSuppressionRegardlessOfCoverage(string file, string source, int line) =>
        VerifySource(file, source, $"src/Probe/{file}:{line}: source policy:");

    private static void VerifySource(string file, string source, string refusal)
    {
        using var checkout = new Checkout();
        Checkout.AddProjects();
        Directory.CreateDirectory("src/Empty");
        File.WriteAllText(Empty, "<Project />\n");
        File.WriteAllText($"src/Probe/{file}", source);
        AddReports(Checkout.Commit(), "");
        using var output = new StringWriter();
        Assert.Equal(1, Entry.Run(["verify", "input", "evidence"], output));
        Assert.Contains(refusal, output.ToString());
    }

    private static void AddReports(string revision, string fault)
    {
        bool noTests = fault == "no-tests";
        Environment.SetEnvironmentVariable("GATE_HEAD_REF", fault == "missing-report" ? "control/s0a-report-missing" : null);
        foreach (string runner in Runners)
        {
            string folder = $"input/gate-raw-{runner}";
            Directory.CreateDirectory(folder);
            string[] built = fault == "built" ? [] : noTests ? [Empty] : [Empty, Probe, Test];
            string[] tested = noTests || fault == "tested" ? [] : [Test];
            var receipt = new RunnerReceipt(fault == "receipt" ? "other" : revision, fault == "runner" ? "other" : runner,
                Directory.GetCurrentDirectory(), built, tested);
            File.WriteAllText(Path.Combine(folder, "receipt.json"), fault == "null-receipt" ? "null" : JsonSerializer.Serialize(receipt));
            if (!noTests)
            {
                folder = Path.Combine(folder, "Contracts.Tests");
                Directory.CreateDirectory(folder);
                WriteTrx(Path.Combine(folder, "tests.trx"), 1, 1);
                WriteReport(Path.Combine(folder, "coverage.opencover.xml"), fault);
            }
        }
    }

    private static void CheckEvidence(string revision, string fault, int status)
    {
        Assert.Equal(0, status);
        using var evidence = JsonDocument.Parse(File.ReadAllText("evidence/raw-counters.json"));
        Assert.Equal(revision, evidence.RootElement.GetProperty("revision").GetString());
        Assert.Equal(2, evidence.RootElement.GetProperty("counts").GetProperty("Branches").GetInt32());
        Assert.Equal("no product sources", evidence.RootElement.GetProperty("files")[0].GetProperty("classification").GetString());
        var import = XDocument.Load("evidence/coverage.xml");
        Assert.Single(import.Descendants("lineToCover"));
        Assert.Equal(Source, (string?)Assert.Single(import.Descendants("file")).Attribute("path"));
        var proofs = evidence.RootElement.GetProperty("noExecutableLines").EnumerateArray().ToArray();
        var probe = evidence.RootElement.GetProperty("files")[1];
        Assert.Equal(fault == "declarations" ? "contains declarations without executable lines" : "measured",
            probe.GetProperty("classification").GetString());
        foreach (string runner in Runners)
            Assert.Equal(Source, Assert.Single(probe.GetProperty("measuredByRunner").GetProperty(runner).EnumerateArray()).GetString());
        if (fault != "declarations")
        {
            Assert.Empty(proofs);
            return;
        }

        Assert.Equal(Declarations.Length * Runners.Length, proofs.Length);
        foreach (var (name, _, reason) in Declarations)
        foreach (string runner in Runners)
        {
            var proof = Assert.Single(proofs, proof => proof.GetProperty("path").GetString() == $"src/Probe/{name}.cs"
                && proof.GetProperty("runner").GetString() == runner);
            Assert.Equal($"declarations only: {reason}", proof.GetProperty("reason").GetString());
        }
    }

    private static readonly (string Name, string Source, string Reason)[] Declarations =
    [
        ("Mode", "#region Values\nnamespace Demo { enum Mode { Off, On = Off + 1 } }\n#endregion", "enum"),
        ("IProbe", """
            #nullable enable
            namespace Demo;
            using Action = System.Action;
            [System.Obsolete(nameof(IProbe))]
            interface IProbe
            {
                string Name { get; }
                public int this[int key] { get; }
                public int Read(int size = +1);
                new int Count();
                event Action Updated;
            }
            """, "interface without implementation"),
        ("Handler", "namespace Demo; delegate void Handler(int value = default, int other = default(int));", "delegate"),
        ("Limits", """
            namespace Demo;
            static class Limits
            {
                public const int Min = -1, Max = (int)(1L << 2), Mask = ~0;
                public const bool Valid = !false;
            }
            """, "static class with constants only"),
    ];

    [Fact]
    public void CliRefusesWrongOrDirtyCheckoutAndDoesNotRunSonarWithoutToken()
    {
        using var checkout = new Checkout();
        Checkout.AddProjects();
        string revision = Checkout.Commit();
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
        Checkout.Commit();
        using var output = new StringWriter();
        Assert.Equal(1, Entry.Run(["collect", "unknown"], output));
        Assert.Contains("unknown runner", output.ToString());
        Environment.SetEnvironmentVariable("GATE_RUNNER", "windows-2025");
        Assert.Equal(0, Entry.Run(["collect", "raw"], output));
        Assert.True(File.Exists("raw/receipt.json"));
    }

    [Fact]
    public void SonarOrchestrationBuildsTheCheckoutBeforeQueryingItsTask()
    {
        using var checkout = new Checkout();
        Directory.CreateDirectory("src/Probe");
        File.WriteAllText(Probe, """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>""");
        File.WriteAllText(Source, "public class Probe { public int Read() => 1; }\n");
        File.WriteAllText("src/Probe/packages.lock.json", """{"version":1,"dependencies":{"net10.0":{}}}""");
        Directory.CreateDirectory("tools/gate");
        File.WriteAllText("tools/gate/tool-versions.json", """{"sonarScanner":"12.2.0"}""");
        string revision = Checkout.Commit();
        const string dll = "src/Probe/bin/Release/net10.0/Probe.dll";
        string evidence = Directory.CreateDirectory("evidence").FullName;
        File.WriteAllText(Path.Combine(evidence, "coverage.xml"), """
            <coverage><file path="src/Probe/Probe.cs">
              <lineToCover lineNumber="1" covered="true" branchesToCover="2" coveredBranches="2" />
              <lineToCover lineNumber="2" covered="true" /><lineToCover lineNumber="3" covered="true" />
            </file></coverage>
            """);
        const string task = "evidence/scanner/report-task.txt";
        Environment.SetEnvironmentVariable("SONAR_TOKEN", "fixture");
        SonarAnalysis.Run(evidence, revision, SonarAnalysisTests.MainAnalysisApi(revision), (_, args, _) =>
            {
                if (args[0] == "end")
                {
                    Assert.True(File.Exists(dll));
                    File.WriteAllText(task, "ceTaskId=task\n");
                }
                return "";
            });
        Assert.True(File.Exists("evidence/scanner/analysis.json"));
    }

    [Fact]
    public void OnlyTheNamedScannerInheritsTheSonarCredential()
    {
        using var checkout = new Checkout();
        Environment.SetEnvironmentVariable("SONAR_TOKEN", "fixture");
        Assert.False(ExternalCalls.StartInfo("dotnet", ["build"], false).Environment.ContainsKey("SONAR_TOKEN"));
        Assert.False(ExternalCalls.StartInfo("git", ["--version"], true).Environment.ContainsKey("SONAR_TOKEN"));
        Assert.Equal("fixture", ExternalCalls.StartInfo("dotnet-sonarscanner.exe", ["begin"], true).Environment["SONAR_TOKEN"]);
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
        report.Descendants("File").Single().SetAttributeValue("fullPath",
            Path.GetFullPath(fault == "foreign-source" ? "src/Probe/Foreign.cs" : Source));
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
        private readonly Dictionary<string, string?> env = new[] { "GATE_REVISION", "GATE_RUNNER", "GATE_HEAD_REF", "GATE_PR", "SONAR_TOKEN" }
            .ToDictionary(key => key, Environment.GetEnvironmentVariable);

        public Checkout()
        {
            Directory.SetCurrentDirectory(directory.FullName);
            foreach (string key in env.Keys)
                Environment.SetEnvironmentVariable(key, null);
            Git("init", "-q");
        }

        public static void AddProjects(bool secondSource = false)
        {
            Directory.CreateDirectory("src/Probe");
            Directory.CreateDirectory("tests/Contracts.Tests");
            File.WriteAllText(Source, "class Probe { static int Value() => 1; }\n");
            if (secondSource)
                File.WriteAllText("src/Probe/Unaccounted.cs", "class Unaccounted { }\n");
            File.WriteAllText(Probe, "<Project />\n");
            File.WriteAllText("tests/Contracts.Tests/Tests.cs", "class Tests { }\n");
            File.WriteAllText(Test, "<Project><ItemGroup><ProjectReference Include=\"../../src/Probe/Probe.csproj\" /></ItemGroup></Project>\n");
        }

        public static string Commit()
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
            foreach (var file in directory.EnumerateFiles("*", SearchOption.AllDirectories))
                file.IsReadOnly = false;
            directory.Delete(recursive: true);
        }

        private static string Git(params string[] args) => ExternalCalls.Run("git", args);
    }
}
