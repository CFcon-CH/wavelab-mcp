using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WaveLab.Gate;

public sealed record SonarScope(string Revision, string PullRequest, string HeadRef, string BaseRef, string BaseSha);
public sealed record ScannerResult(string EvidenceDirectory, string TaskId, Counts Overall, Counts? NewCode);

public static class SonarAnalysis
{
    private const string Project = "CFcon-CH_wavelab-mcp";
    private const string Organization = "cfcon-ch";
    private static readonly string[] CoverageMetrics = ["lines_to_cover", "uncovered_lines", "conditions_to_cover", "uncovered_conditions"];
    private static readonly string[] ZeroMetrics = ["bugs", "vulnerabilities", "code_smells", "security_hotspots", "duplicated_lines"];
    private static readonly string[] Ratings = ["reliability_rating", "security_rating", "security_review_rating"];

    public static void Run(string evidence, string revision,
        HttpMessageHandler? transport = null, Func<string, string[], bool, string>? command = null)
    {
        string token = Env("SONAR_TOKEN");
        var scope = new SonarScope(revision, Env("GATE_PR"), Env("GATE_HEAD_REF"), Env("GATE_BASE_REF"), Env("GATE_BASE_SHA"));
        using var client = new HttpClient(transport ?? new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(30) };
        var scan = Scan(evidence, scope, token, "tools/gate/tool-versions.json", OperatingSystem.IsWindows(),
            command ?? ExternalCalls.Run, BuildProjects);
        ReadEvidence(client, token, scope, scan, Thread.Sleep);
    }

    private static void BuildProjects() => Entry.Build(ProjectInventory.Read(), scan: true, Entry.Dotnet);

    public static ScannerResult Scan(string evidence, SonarScope scope, string token, string pins, bool windows,
        Func<string, string[], bool, string> command, Action build)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidDataException("SONAR_TOKEN unavailable; quality gate cannot be evaluated");
        string[] options = PullRequestOptions(scope.PullRequest, scope.HeadRef, scope.BaseRef);
        string import = Path.Combine(evidence, "coverage.xml");
        var coverage = XDocument.Load(import);
        Counts overall = CountImport(coverage, _ => _ => true);
        Counts? newCode = null;
        if (scope.PullRequest.Length != 0)
        {
            string baseline = BaseRevision(scope.BaseSha);
            newCode = CountImport(coverage, file => NewLines(command("git",
                ["diff", "--no-ext-diff", "--no-renames", "--unified=0", $"{baseline}...HEAD", "--", file], false)));
        }
        string sonar = Path.Combine(evidence, "scanner");
        Directory.CreateDirectory(sonar);
        string taskFile = Path.Combine(sonar, "report-task.txt");
        string scanner = InstallScanner(Path.Combine(Path.GetDirectoryName(evidence)!, "gate-scanner-tool"), pins, windows, command);
        command(scanner, ["begin", $"/k:{Project}", $"/o:{Organization}", "/d:sonar.host.url=https://sonarcloud.io",
            $"/d:sonar.token={token}", $"/d:sonar.scm.revision={scope.Revision}", $"/d:sonar.coverageReportPaths={import}",
            $"/d:sonar.scanner.metadataFilePath={taskFile}", .. options], true);
        build();
        command(scanner, ["end", $"/d:sonar.token={token}"], true);
        return new ScannerResult(sonar, TaskId(File.ReadLines(taskFile)), overall, newCode);
    }

    private static string InstallScanner(string directory, string pinPath, bool windows, Func<string, string[], bool, string> command)
    {
        using var pins = JsonDocument.Parse(File.ReadAllText(pinPath));
        command("dotnet", ["tool", "install", "dotnet-sonarscanner", "--tool-path", directory, "--version",
            Value(pins.RootElement, "sonarScanner"), "--source", "https://api.nuget.org/v3/index.json"], false);
        return Path.Combine(directory, windows ? "dotnet-sonarscanner.exe" : "dotnet-sonarscanner");
    }

    public static string[] PullRequestOptions(string pr, string branch, string baseRef)
    {
        if (pr.Length == 0)
            return [];
        if (!int.TryParse(pr, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number <= 0 || branch.Length == 0 || baseRef != "main")
            throw new InvalidDataException("invalid PR scope for Sonar");
        return [$"/d:sonar.pullrequest.key={pr}", $"/d:sonar.pullrequest.branch={branch}", $"/d:sonar.pullrequest.base={baseRef}"];
    }

    public static string TaskId(IEnumerable<string> metadata) => metadata.Single(line => line.StartsWith("ceTaskId=", StringComparison.Ordinal))[9..];

    public static void ReadEvidence(HttpClient client, string token, SonarScope target, ScannerResult scan, Action<TimeSpan> pause)
    {
        string pr = target.PullRequest;
        string revision = target.Revision;
        var (sonar, taskId, overall, newCode) = scan;
        var scope = pr.Length == 0 ? ("branch", "main") : ("pullRequest", pr);
        string analysisId = WaitForAnalysis(client, token, taskId, pr, pause);
        string snapshot = RevisionSnapshot(client, scope, revision, analysisId);
        string requested = string.Join(',', newCode is null ? MetricKeys("") : MetricKeys("").Concat(MetricKeys("new_")));
        var values = ExternalCalls.GetSonar(client, "", "api/measures/component", ("component", Project), scope, ("metricKeys", requested));
        var metrics = values.GetProperty("component").GetProperty("measures").EnumerateArray()
            .ToDictionary(item => Value(item, "metric"), MetricValue, StringComparer.Ordinal);
        var status = ExternalCalls.GetSonar(client, "", "api/qualitygates/project_status", ("analysisId", analysisId)).GetProperty("projectStatus");
        var gate = ExternalCalls.GetSonar(client, token, "api/qualitygates/get_by_project", ("project", Project), ("organization", Organization));
        var issues = ExternalCalls.GetSonar(client, "", "api/issues/search", ("componentKeys", Project), scope,
            ("resolved", "false"), ("ps", "1")).GetProperty("total").GetInt32();
        if (snapshot != RevisionSnapshot(client, scope, revision, analysisId))
            throw new InvalidDataException("sonar scope changed during evidence collection");
        var importedOverall = ReadCounts(metrics, "");
        var importedNew = newCode is null ? null : ReadCounts(metrics, "new_");
        Entry.Write(Path.Combine(sonar, "analysis.json"), new
        {
            revision, scope = scope.Item2, analysisId, taskId, snapshot, gate, status, issues, metrics,
            overall = new { raw = overall, imported = importedOverall },
            newCode = newCode is null ? null : new { raw = newCode, imported = importedNew,
                noMeasurableLines = newCode.Lines == 0, noMeasurableConditions = newCode.Branches == 0 },
        });
        RequireCoverage(overall, importedOverall, "");
        if (newCode is not null)
            RequireCoverage(newCode, importedNew!, "new_");
        RequireQuality(metrics, issues, Value(status, "status"), newCode);
    }

    private static IEnumerable<string> MetricKeys(string prefix) => CoverageMetrics.Select(key => prefix + key).Concat(QualityKeys(prefix));

    private static IEnumerable<string> QualityKeys(string prefix) => ZeroMetrics.Concat(Ratings)
        .Select(key => prefix + key).Append(prefix.Length == 0 ? "sqale_rating" : "new_maintainability_rating");

    private static void RequireQuality(IReadOnlyDictionary<string, int> metrics, int issues, string status, Counts? newCode)
    {
        var keys = newCode is null ? QualityKeys("") : QualityKeys("").Concat(QualityKeys("new_"));
        bool noMeasurableNewLines = newCode is { Lines: 0 };
        foreach (string key in keys)
        {
            int expected = key.EndsWith("_rating", StringComparison.Ordinal) ? 1 : 0;
            bool valid = metrics.TryGetValue(key, out int actual)
                ? actual == expected
                : key == "new_duplicated_lines" && noMeasurableNewLines;
            if (!valid)
                throw new InvalidDataException($"sonar metric {key} outside acceptance threshold (expected {expected})");
        }
        if (issues != 0 || status != "OK")
            throw new InvalidDataException("sonar quality gate not OK or unresolved issues present");
    }

    public static string WaitForAnalysis(HttpClient client, string token, string taskId, string pr, Action<TimeSpan> pause, int attempts = 90)
    {
        for (int i = 0; i < attempts; i++)
        {
            var task = ExternalCalls.GetSonar(client, token, "api/ce/task", ("id", taskId)).GetProperty("task");
            string status = Value(task, "status");
            if (status == "SUCCESS")
            {
                if (Value(task, "id") != taskId || Value(task, "componentKey") != Project || OptionalValue(task, "pullRequest") != pr)
                    throw new InvalidDataException("sonar compute engine task belongs to a different project or PR");
                return Value(task, "analysisId");
            }
            if (status is not ("PENDING" or "IN_PROGRESS"))
                throw new InvalidDataException($"sonar compute engine did not succeed: {status}");
            pause(TimeSpan.FromSeconds(5));
        }
        throw new InvalidDataException("sonar compute engine timeout");
    }

    private static string RevisionSnapshot(HttpClient client, (string Key, string Value) scope, string revision, string analysisId)
    {
        if (scope.Key == "pullRequest")
        {
            var list = ExternalCalls.GetSonar(client, "", "api/project_pull_requests/list", ("project", Project));
            var pr = list.GetProperty("pullRequests").EnumerateArray().Single(item => Value(item, "key") == scope.Value);
            if (Value(pr.GetProperty("commit"), "sha") != revision)
                throw new InvalidDataException("sonar PR revision differs from checkout");
            return Value(pr, "analysisDate");
        }
        var analyses = ExternalCalls.GetSonar(client, "", "api/project_analyses/search", ("project", Project), scope, ("ps", "1"));
        var analysis = analyses.GetProperty("analyses")[0];
        if (Value(analysis, "key") != analysisId || Value(analysis, "revision") != revision)
            throw new InvalidDataException("sonar overall analysis or revision differs from checkout");
        return analysisId;
    }

    private static int MetricValue(JsonElement item)
    {
        string value = item.TryGetProperty("value", out var direct) ? direct.GetString()!
            : Value(item.TryGetProperty("period", out var period) ? period : item.GetProperty("periods")[0], "value");
        decimal result = decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);
        return result == decimal.Truncate(result) && result >= 0 ? decimal.ToInt32(result)
            : throw new InvalidDataException("Sonar did not return an integer counter");
    }

    public static Counts ReadCounts(IReadOnlyDictionary<string, int> metrics, string prefix)
    {
        int Count(string key)
        {
            if (metrics.TryGetValue(prefix + key, out int value))
                return value;
            if (prefix == "new_")
                return 0;
            throw new InvalidDataException($"Sonar did not return coverage metric {prefix}{key}");
        }
        return new Counts(Count(CoverageMetrics[0]), Count(CoverageMetrics[1]), Count(CoverageMetrics[2]), Count(CoverageMetrics[3]));
    }

    public static void RequireCoverage(Counts raw, Counts imported, string prefix)
    {
        if (raw != imported || (prefix.Length == 0 && (raw.Lines == 0 || raw.Branches == 0)))
            throw new InvalidDataException($"sonar {prefix} coverage: raw coverage counters disagree with Sonar or have zero denominator");
    }

    public static Counts CountImport(XDocument imported, Func<string, Func<int, bool>> filter)
    {
        var lines = imported.Descendants("file").SelectMany(file =>
        {
            var contains = filter((string)file.Attribute("path")!);
            return file.Elements("lineToCover").Where(line => contains((int)line.Attribute("lineNumber")!));
        }).ToArray();
        int branches = lines.Sum(line => (int?)line.Attribute("branchesToCover") ?? 0);
        return new Counts(lines.Length, lines.Count(line => !(bool)line.Attribute("covered")!), branches,
            branches - lines.Sum(line => (int?)line.Attribute("coveredBranches") ?? 0));
    }

    public static Func<int, bool> NewLines(string diff)
    {
        var ranges = Regex.Matches(diff, @"^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@", RegexOptions.Multiline, TimeSpan.FromSeconds(5))
            .Select(match => (Start: int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), Length: match.Groups[2].Success
                ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 1)).ToArray();
        return line => ranges.Any(range => line >= range.Start && line - range.Start < range.Length);
    }

    public static string BaseRevision(string revision)
    {
        if (revision.Length != 40 || !revision.All(Uri.IsHexDigit))
            throw new InvalidDataException("missing or invalid PR base revision");
        return revision;
    }

    private static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "";
    private static string Value(JsonElement value, string key) => value.GetProperty(key).GetString()
        ?? throw new InvalidDataException($"Sonar did not return {key}");
    private static string OptionalValue(JsonElement value, string key) => value.TryGetProperty(key, out var property) ? property.GetString() ?? "" : "";
}
