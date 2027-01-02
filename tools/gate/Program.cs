using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WaveLab.Gate;

public sealed record RunnerReceipt(string Revision, string Runner, string Checkout, string[] Built, string[] Tested);

public static class Entry
{
    private static readonly string[] Runners = ["ubuntu-24.04", "macos-15", "windows-2025"];
    private const string CoverageFile = "coverage.opencover.xml";
    private const string ContractsTests = "tests/Contracts.Tests/Contracts.Tests.csproj";
    private const string TestDoubles = "tests/TestDoubles/TestDoubles.csproj";
    private static readonly HashSet<string> TestDoubleSuites = new(StringComparer.Ordinal)
    {
        ContractsTests,
        "tests/Bridge.Tests/Bridge.Tests.csproj",
        "tests/Session.Tests/Session.Tests.csproj",
        "tests/Transport.Tests/Transport.Tests.csproj",
    };

    public static int Main(string[] args) => Run(args, Console.Error);

    public static int Run(string[] args, TextWriter output)
    {
        try
        {
            switch (args)
            {
                case ["collect", var raw]: Collect(Path.GetFullPath(raw)); break;
                case ["verify", var inputs, var evidence]: Verify(Path.GetFullPath(inputs), Path.GetFullPath(evidence)); break;
                case ["sonar", var evidence]: SonarAnalysis.Run(Path.GetFullPath(evidence), Revision()); break;
                default:
                    output.WriteLine("usage: Gate collect <raw> | verify <inputs> <evidence> | sonar <evidence>");
                    return 1;
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Xml.XmlException or JsonException or HttpRequestException)
        {
            output.WriteLine(ex.Message);
            return 1;
        }
    }

    public static string Revision()
    {
        string revision = ExternalCalls.Run("git", ["rev-parse", "HEAD"]).Trim();
        if (Environment.GetEnvironmentVariable("GATE_REVISION") != revision)
            throw new InvalidDataException("checkout revision differs from GATE_REVISION");
        if (ExternalCalls.Run("git", ["status", "--porcelain", "--untracked-files=no"]).Length != 0)
            throw new InvalidDataException("checkout has changes to tracked inputs");
        return revision;
    }

    private static void Collect(string raw)
    {
        string revision = Revision();
        string runner = Environment.GetEnvironmentVariable("GATE_RUNNER") ?? "";
        CollectForRunner(raw, revision, runner, ProjectInventory.Read(), Dotnet);
    }

    public static void CollectForRunner(string raw, string revision, string runner, GateProject[] projects, Action<string[]> dotnet)
    {
        if (!Runners.Contains(runner, StringComparer.Ordinal))
            throw new InvalidDataException("unknown runner");
        Directory.CreateDirectory(raw);
        var inventory = projects.Where(project => project.RunsOn(runner)).ToArray();
        string[] built = Build(inventory, scan: false, dotnet);
        var tested = new List<string>();
        foreach (var project in inventory.Where(ProjectInventory.HasTests))
        {
            string output = ReportDirectory(raw, project);
            Directory.CreateDirectory(output);
            dotnet(["test", project.Path, "-c", "Release", "--no-build", "--no-restore", "--results-directory", output,
                "--logger", "trx;LogFileName=tests.trx", "-p:CollectCoverage=true", "-p:CoverletOutputFormat=opencover",
                "-p:UseSourceLink=false", $"-p:CoverletOutput={Path.Combine(output, CoverageFile)}"]);
            ValidateTests(Path.Combine(output, "tests.trx"));
            tested.Add(project.Path);
        }
        Write(Path.Combine(raw, "receipt.json"), new RunnerReceipt(revision, runner, Directory.GetCurrentDirectory(), built, tested.ToArray()));
    }

    public static string[] Build(GateProject[] projects, bool scan, Action<string[]> dotnet)
    {
        var built = new List<string>();
        foreach (var project in projects)
        {
            dotnet(["restore", project.Path, "--locked-mode"]);
            string[] build = ["build", project.Path, "-c", "Release", "--no-restore", "--no-incremental"];
            // Scanner diagnostics are findings, not build failures. Collect already enforces compiler warnings.
            dotnet(scan ? build : [.. build, "-warnaserror"]);
            built.Add(project.Path);
        }
        return built.ToArray();
    }

    private static void Verify(string inputs, string evidence)
    {
        Directory.CreateDirectory(evidence);
        string revision = Revision();
        var inventory = ProjectInventory.Read();
        var product = inventory.Where(project => !project.Test).ToArray();
        var sources = product.SelectMany(project => project.Sources).ToDictionary(path => path, SourcePolicy.Read, StringComparer.Ordinal);
        var all = new CoverageData();
        var runs = new Dictionary<string, Counts>(StringComparer.Ordinal);
        var measured = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var proofs = new List<SourceProof>();
        string control = Controls.Select(Environment.GetEnvironmentVariable("GATE_HEAD_REF") ?? "");
        foreach (string runner in Runners)
        {
            var coverage = ReadRunner(Path.Combine(inputs, $"gate-raw-{runner}"), inventory, revision, runner, control);
            var runnerFiles = coverage.Files.ToHashSet(StringComparer.Ordinal);
            RecordProofs(product, runnerFiles, runner, sources, proofs);
            measured.Add(runner, runnerFiles);
            all.Merge(coverage);
            var runnerCounts = coverage.Count();
            runs.Add(runner, runnerCounts);
            Write(Path.Combine(evidence, $"raw-counters-{runner}.json"), new { revision, runner, counts = runnerCounts });
        }
        var counts = all.Count();
        var provenPaths = proofs.Select(proof => proof.Path).ToHashSet(StringComparer.Ordinal);
        var files = product.Select(p => new
        {
            project = p.Path, sourceFiles = p.Sources, runners = Runners.Where(p.RunsOn),
            classification = p.Sources.Length switch
            {
                0 => "no product sources",
                _ when p.Sources.Any(provenPaths.Contains) => "contains declarations without executable lines",
                _ => "measured",
            },
            measuredByRunner = Runners.Where(p.RunsOn).ToDictionary(runner => runner,
                runner => p.Sources.Where(measured[runner].Contains), StringComparer.Ordinal),
        });
        var noExecutableLines = proofs.Select(proof => new { path = proof.Path, runner = proof.Runner, reason = proof.Reason });
        Write(Path.Combine(evidence, "raw-counters.json"), new { revision, counts, files, runs, noExecutableLines });
        all.ToImport().Save(Path.Combine(evidence, "coverage.xml"));
        if (counts.Lines == 0 || counts.Branches == 0 || counts.MissedLines != 0 || counts.MissedBranches != 0)
            throw new InvalidDataException($"coverage threshold: {counts.MissedLines}/{counts.Lines} missed lines; {counts.MissedBranches}/{counts.Branches} missed conditions");
    }

    private sealed record SourceProof(string Path, string Runner, string Reason);

    private static void RecordProofs(GateProject[] product, HashSet<string> measured, string runner,
        Dictionary<string, CompilationUnitSyntax> sources, List<SourceProof> proofs)
    {
        // ReadRunner already refuses files outside the report's permitted project inventory.
        var unproven = new List<string>();
        foreach (string path in product.Where(RunsOnRunner).SelectMany(project => project.Sources)
            .Where(IsUnmeasured).Order(StringComparer.Ordinal))
        {
            if (SourcePolicy.Proof(sources[path]) is { } reason)
                proofs.Add(new SourceProof(path, runner, reason));
            else
                unproven.Add(path);
        }
        if (unproven.Count != 0)
            throw new InvalidDataException($"coverage report incomplete: source inventory differs for {runner}; unproven: {string.Join(", ", unproven)}");

        bool RunsOnRunner(GateProject project) => project.RunsOn(runner);
        bool IsUnmeasured(string path) => !measured.Contains(path);
    }

    private static CoverageData ReadRunner(string raw, GateProject[] inventory, string revision, string runner, string control)
    {
        var receipt = JsonSerializer.Deserialize<RunnerReceipt>(File.ReadAllText(Path.Combine(raw, "receipt.json")))
            ?? throw new InvalidDataException("missing runner receipt");
        var projects = inventory.Where(project => project.RunsOn(runner)).ToArray();
        var tests = projects.Where(ProjectInventory.HasTests).ToArray();
        if (receipt.Revision != revision || receipt.Runner != runner
            || !receipt.Built.SequenceEqual(projects.Select(project => project.Path))
            || !receipt.Tested.SequenceEqual(tests.Select(project => project.Path)))
            throw new InvalidDataException($"runner receipt misassigned or incomplete: {runner}");
        var coverage = new CoverageData();
        foreach (var test in tests)
        {
            string directory = ReportDirectory(raw, test);
            ValidateTests(Path.Combine(directory, "tests.trx"));
            string report = Path.Combine(directory, CoverageFile);
            if (runner == "ubuntu-24.04" && test.Path == ContractsTests)
                report = Controls.Report(control, report);
            var references = ProjectInventory.References(test.Path);
            var permitted = projects.Where(p => !p.Test && references.Contains(p.Path)).ToArray();
            var testDouble = TestDoubleSuites.Contains(test.Path) && references.Contains(TestDoubles)
                ? projects.SingleOrDefault(p => p.Path == TestDoubles) : null;
            CoverageReports.Read(report, receipt.Checkout, permitted, coverage, testDouble: testDouble);
        }
        return coverage;
    }

    private static void ValidateTests(string path)
    {
        XElement counters = XDocument.Load(path).Descendants().Single(element => element.Name.LocalName == "Counters");
        int total = (int?)counters.Attribute("total") ?? 0;
        if (total <= 0 || (int?)counters.Attribute("passed") != total)
            throw new InvalidDataException("test results incomplete: not all tests executed and passed");
    }

    private static readonly JsonSerializerOptions EvidenceJson = new() { WriteIndented = true };

    public static void Write<T>(string path, T value) => File.WriteAllText(path,
        JsonSerializer.Serialize(value, EvidenceJson));

    private static string ReportDirectory(string output, GateProject test) => Path.Combine(output, Path.GetFileNameWithoutExtension(test.Path));
    internal static void Dotnet(string[] arguments) => Console.Write(ExternalCalls.Run("dotnet", arguments));
}
