using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WaveLab.Gate;

public static class SonarAnalysis
{
    private const string Project = "CFcon-CH_wavelab-mcp";
    private const string Organization = "cfcon-ch";
    private static readonly string[] CoverageMetrics = ["lines_to_cover", "uncovered_lines", "conditions_to_cover", "uncovered_conditions"];
    private static readonly string[] OtherMetrics = ["bugs", "vulnerabilities", "code_smells", "security_hotspots", "duplicated_lines",
        "reliability_rating", "security_rating", "maintainability_rating", "security_review_rating"];

    public static void Run(string evidence, string revision)
    {
        string token = Env("SONAR_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidDataException("SONAR_TOKEN unavailable; quality gate cannot be evaluated");
        string pr = Env("GATE_PR");
        string branch = Env("GATE_HEAD_REF");
        string baseRef = Env("GATE_BASE_REF");
        var sonar = Path.Combine(evidence, "scanner");
        string toolDirectory = Path.Combine(Path.GetDirectoryName(evidence)!, "gate-scanner-tool");
        string scanner = Path.Combine(toolDirectory, OperatingSystem.IsWindows() ? "dotnet-sonarscanner.exe" : "dotnet-sonarscanner");
        using var pins = JsonDocument.Parse(File.ReadAllText("tools/gate/tool-versions.json"));
        string version = Value(pins.RootElement, "sonarScanner");
        ExternalCalls.Run("dotnet", ["tool", "install", "dotnet-sonarscanner", "--tool-path", toolDirectory, "--version", version,
            "--source", "https://api.nuget.org/v3/index.json"]);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        Counts overall = CountImport(evidence, "");
        if (pr.Length != 0)
        {
            if (!int.TryParse(pr, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number <= 0 || branch.Length == 0 || baseRef != "main")
                throw new InvalidDataException("invalid PR scope for Sonar");
            ScanAndRead(client, token, scanner, sonar, evidence, revision, ("pullRequest", pr),
                [$"/d:sonar.pullrequest.key={pr}", $"/d:sonar.pullrequest.branch={branch}", $"/d:sonar.pullrequest.base={baseRef}"],
                CountImport(evidence, BaseRevision()), "new_");
        }
        string fullBranch = pr.Length == 0 ? "main" : branch;
        ScanAndRead(client, token, scanner, sonar, evidence, revision, ("branch", fullBranch),
            pr.Length == 0 ? [] : [$"/d:sonar.branch.name={fullBranch}"], overall, "");
    }

    private static void ScanAndRead(HttpClient client, string token, string scanner, string sonar, string evidence,
        string revision, (string Key, string Value) scope, string[] options, Counts raw, string prefix)
    {
        Directory.CreateDirectory(sonar);
        string label = scope.Key == "branch" ? "overall" : "pr";
        string taskFile = Path.Combine(sonar, $"{label}-report-task.txt");
        string import = Path.Combine(evidence, "coverage.xml");
        ExternalCalls.Run(scanner, ["begin", $"/k:{Project}", $"/o:{Organization}", "/d:sonar.host.url=https://sonarcloud.io",
            $"/d:sonar.token={token}", $"/d:sonar.scm.revision={revision}", $"/d:sonar.coverageReportPaths={import}",
            $"/d:sonar.scanner.metadataFilePath={taskFile}", .. options], true);
        Entry.Build(ProjectInventory.Read(), scan: true);
        ExternalCalls.Run(scanner, ["end", $"/d:sonar.token={token}"], true);
        string taskId = File.ReadLines(taskFile).Single(line => line.StartsWith("ceTaskId=", StringComparison.Ordinal))[9..];
        string analysisId = WaitForAnalysis(client, token, taskId);
        RequireRevision(client, token, scope, revision, analysisId);
        string[] metricKeys = [.. CoverageMetrics, .. OtherMetrics];
        string requested = string.Join(',', metricKeys.Select(key => prefix + key));
        var values = ExternalCalls.GetSonar(client, "", "api/measures/component", ("component", Project), scope, ("metricKeys", requested));
        var metrics = values.GetProperty("component").GetProperty("measures").EnumerateArray()
            .ToDictionary(item => Value(item, "metric"), MetricValue, StringComparer.Ordinal);
        Counts imported = ReadCounts(metrics, prefix);
        var status = ExternalCalls.GetSonar(client, "", "api/qualitygates/project_status", ("analysisId", analysisId)).GetProperty("projectStatus");
        var gate = ExternalCalls.GetSonar(client, token, "api/qualitygates/get_by_project", ("project", Project), ("organization", Organization));
        var issues = ExternalCalls.GetSonar(client, "", "api/issues/search", ("componentKeys", Project), scope,
            ("resolved", "false"), ("ps", "1")).GetProperty("total").GetInt32();
        RequireRevision(client, token, scope, revision, analysisId);
        Entry.Write(Path.Combine(sonar, $"{label}.json"), new { revision, scope = scope.Value, analysisId, taskId, gate, status, raw, imported, issues, metrics });
        if (raw != imported || raw.Lines == 0 || raw.Branches == 0)
            throw new InvalidDataException($"sonar {label}: raw coverage counters disagree with Sonar or have zero denominator");
        if (issues != 0 || Value(status, "status") != "OK" || OtherMetrics.Any(key =>
            !metrics.TryGetValue(prefix + key, out int value) || value != (key.EndsWith("_rating", StringComparison.Ordinal) ? 1 : 0)))
            throw new InvalidDataException($"sonar {label}: gate, issues, hotspots, ratings or duplication outside acceptance threshold");
    }

    private static string WaitForAnalysis(HttpClient client, string token, string taskId)
    {
        for (int i = 0; i < 90; i++)
        {
            var task = ExternalCalls.GetSonar(client, token, "api/ce/task", ("id", taskId)).GetProperty("task");
            string status = Value(task, "status");
            if (status == "SUCCESS")
                return Value(task, "analysisId");
            if (status is not ("PENDING" or "IN_PROGRESS"))
                throw new InvalidDataException($"sonar compute engine did not succeed: {status}");
            Thread.Sleep(TimeSpan.FromSeconds(5));
        }
        throw new InvalidDataException("sonar compute engine timeout");
    }

    private static void RequireRevision(HttpClient client, string token, (string Key, string Value) scope, string revision, string analysisId)
    {
        if (scope.Key == "pullRequest")
        {
            var prs = ExternalCalls.GetSonar(client, "", "api/project_pull_requests/list", ("project", Project));
            var pr = prs.GetProperty("pullRequests").EnumerateArray().Single(item => Value(item, "key") == scope.Value);
            if (Value(pr.GetProperty("commit"), "sha") != revision)
                throw new InvalidDataException("sonar PR revision differs from checkout");
            var latest = ExternalCalls.GetSonar(client, token, "api/ce/component", ("component", Project), scope).GetProperty("current");
            if (Value(latest, "analysisId") != analysisId)
                throw new InvalidDataException("sonar PR analysis changed during evidence collection");
        }
        else
        {
            var list = ExternalCalls.GetSonar(client, "", "api/project_analyses/search", ("project", Project), scope, ("ps", "1"));
            var analysis = list.GetProperty("analyses")[0];
            if (Value(analysis, "key") != analysisId || Value(analysis, "revision") != revision)
                throw new InvalidDataException("sonar overall analysis or revision differs from checkout");
        }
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
        int Count(string key) => metrics.TryGetValue(prefix + key, out int value) ? value
            : throw new InvalidDataException($"Sonar did not return coverage metric {prefix}{key}");
        return new Counts(Count(CoverageMetrics[0]), Count(CoverageMetrics[1]), Count(CoverageMetrics[2]), Count(CoverageMetrics[3]));
    }

    private static Counts CountImport(string evidence, string baseRef)
    {
        var imported = XDocument.Load(Path.Combine(evidence, "coverage.xml"));
        var lines = imported.Descendants("file").SelectMany(file =>
        {
            var ranges = baseRef.Length == 0 ? null : NewLines(baseRef, (string)file.Attribute("path")!);
            return file.Elements("lineToCover").Where(line => ranges is null || ranges((int)line.Attribute("lineNumber")!));
        }).ToArray();
        int branches = lines.Sum(line => (int?)line.Attribute("branchesToCover") ?? 0);
        return new Counts(lines.Length, lines.Count(line => !(bool)line.Attribute("covered")!), branches,
            branches - lines.Sum(line => (int?)line.Attribute("coveredBranches") ?? 0));
    }

    private static Func<int, bool> NewLines(string baseRef, string file)
    {
        string diff = ExternalCalls.Run("git", ["diff", "--no-ext-diff", "--no-renames", "--unified=0", $"{baseRef}...HEAD", "--", file]);
        var ranges = Regex.Matches(diff, @"^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@", RegexOptions.Multiline, TimeSpan.FromSeconds(5))
            .Select(match => (Start: int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), Length: match.Groups[2].Success
                ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 1)).ToArray();
        return line => ranges.Any(range => line >= range.Start && line - range.Start < range.Length);
    }

    private static string BaseRevision()
    {
        string revision = Env("GATE_BASE_SHA");
        if (revision.Length != 40 || !revision.All(Uri.IsHexDigit))
            throw new InvalidDataException("missing or invalid PR base revision");
        return revision;
    }

    private static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "";
    private static string Value(JsonElement value, string key) => value.GetProperty(key).GetString()
        ?? throw new InvalidDataException($"Sonar did not return {key}");
}
