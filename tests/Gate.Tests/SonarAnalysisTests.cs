using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class SonarAnalysisTests
{
    private const string Revision = "8326a28303b783c952f80c139537f3fb01679970";
    private const string Project = "CFcon-CH_wavelab-mcp";
    private static readonly string[] ExpectedPrOptions =
        ["/d:sonar.pullrequest.key=4", "/d:sonar.pullrequest.branch=feat/s0a-toolchain", "/d:sonar.pullrequest.base=main"];

    [Fact]
    public void GitHunksIncludeAddedRangesButNotDeletionCoordinates()
    {
        var imported = XDocument.Parse("""
            <coverage><file path="src/P.cs">
              <lineToCover lineNumber="2" covered="false" />
              <lineToCover lineNumber="3" covered="true" branchesToCover="2" coveredBranches="1" />
              <lineToCover lineNumber="6" covered="false" />
              <lineToCover lineNumber="8" covered="true" />
            </file></coverage>
            """);
        Assert.Equal(new Counts(4, 2, 2, 1), SonarAnalysis.CountImport(imported, _ => _ => true));
        Assert.Equal(new Counts(3, 1, 2, 1), SonarAnalysis.CountImport(imported, file =>
        {
            Assert.Equal("src/P.cs", file);
            return SonarAnalysis.NewLines("@@ -2,0 +2,2 @@\n@@ -6,1 +6,0 @@\n@@ -9 +8 @@\n");
        }));
    }

    [Fact]
    public void ScanArgumentsUseOnlyPrOptionsAndDemandAnExactBase()
    {
        Assert.Empty(SonarAnalysis.PullRequestOptions("", "", ""));
        Assert.Equal(ExpectedPrOptions,
            SonarAnalysis.PullRequestOptions("4", "feat/s0a-toolchain", "main"));
        Assert.Equal(Revision, SonarAnalysis.BaseRevision(Revision));
        Assert.Equal("analysis-task", SonarAnalysis.TaskId(["projectKey=example", "ceTaskId=analysis-task"]));
        Assert.Throws<InvalidDataException>(() => SonarAnalysis.BaseRevision("main"));
        Assert.Throws<InvalidDataException>(() => SonarAnalysis.BaseRevision(new string('x', 40)));
    }

    [Theory]
    [InlineData("frog", "branch", "main")]
    [InlineData("0", "branch", "main")]
    [InlineData("4", "", "main")]
    [InlineData("4", "branch", "other")]
    public void InvalidPrScopeCannotStartScanner(string pr, string branch, string baseline) =>
        Assert.Throws<InvalidDataException>(() => SonarAnalysis.PullRequestOptions(pr, branch, baseline));

    [Theory]
    [InlineData("PENDING", "timeout")]
    [InlineData("IN_PROGRESS", "timeout")]
    [InlineData("FAILED", "did not succeed: FAILED")]
    public void ComputeEngineCannotReportSuccessFromIncompleteOrFailedTasks(string status, string diagnosis)
    {
        using var client = new HttpClient(new Api(_ => JsonSerializer.Serialize(new { task = new { status } })));
        int pauses = 0;
        var ex = Assert.Throws<InvalidDataException>(() => SonarAnalysis.WaitForAnalysis(client, "", "task", "7", delay =>
        {
            Assert.Equal(TimeSpan.FromSeconds(5), delay);
            pauses++;
        }, 2));
        Assert.Contains(diagnosis, ex.Message);
        Assert.Equal(status == "FAILED" ? 0 : 2, pauses);
    }

    [Theory]
    [InlineData("different", Project, "7")]
    [InlineData("task", "different", "7")]
    [InlineData("task", Project, "8")]
    public void ComputeEngineRejectsAnUnrelatedSuccessfulTask(string id, string project, string pr)
    {
        using var client = new HttpClient(new Api(_ => JsonSerializer.Serialize(new
        {
            task = new { status = "SUCCESS", id, componentKey = project, pullRequest = pr, analysisId = "analysis" },
        })));
        var ex = Assert.Throws<InvalidDataException>(() => SonarAnalysis.WaitForAnalysis(client, "", "task", "7", _ => { }));
        Assert.Contains("different project or PR", ex.Message);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("7", "")]
    [InlineData("7", "measured")]
    [InlineData("7", "docs-only")]
    [InlineData("7", "missing-new-duplication")]
    [InlineData("7", "missing-rating")]
    [InlineData("7", "duplication")]
    [InlineData("7", "missing")]
    [InlineData("7", "fraction")]
    [InlineData("7", "negative")]
    [InlineData("7", "not-ready")]
    [InlineData("7", "gate")]
    [InlineData("7", "issues")]
    [InlineData("7", "revision")]
    [InlineData("7", "changed")]
    [InlineData("7", "not-found")]
    [InlineData("", "revision")]
    [InlineData("", "analysis")]
    public void SonarEvidenceIsDerivedFromOneScopedScan(string pr, string fault)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            bool isPr = pr.Length != 0;
            int revisionReads = 0;
            string Response(HttpRequestMessage message)
            {
                var uri = message.RequestUri!;
                Assert.Equal("sonarcloud.io", uri.Host);
                string query = Uri.UnescapeDataString(uri.Query);
                switch (uri.AbsolutePath)
                {
                    case "/api/ce/task":
                        Assert.Equal("?id=task", query);
                        Assert.Equal("fixture", message.Headers.Authorization?.Parameter);
                        return isPr ? """{"task":{"status":"SUCCESS","id":"task","componentKey":"CFcon-CH_wavelab-mcp","pullRequest":"7","analysisId":"analysis"}}"""
                            : """{"task":{"status":"SUCCESS","id":"task","componentKey":"CFcon-CH_wavelab-mcp","analysisId":"analysis"}}""";
                    case "/api/project_pull_requests/list":
                        Assert.True(isPr);
                        return JsonSerializer.Serialize(new { pullRequests = new object[] { new { key = "6" }, new { key = "7",
                            analysisDate = fault == "changed" ? (++revisionReads).ToString() : "2026-12-31T13:00:00+0000",
                            commit = new { sha = fault == "revision" ? "other" : Revision } } } });
                    case "/api/project_analyses/search":
                        Assert.False(isPr);
                        Assert.Contains("branch=main", query);
                        return JsonSerializer.Serialize(new { analyses = new[] { new { key = fault == "analysis" ? "other" : "analysis",
                            revision = fault == "revision" ? "other" : Revision } } });
                    case "/api/measures/component":
                        Assert.Contains(isPr ? "pullRequest=7" : "branch=main", query);
                        Assert.Contains("sqale_rating", query);
                        Assert.Equal(isPr, query.Contains("new_maintainability_rating", StringComparison.Ordinal));
                        Assert.Null(message.Headers.Authorization);
                        return Measures(isPr, fault);
                    case "/api/qualitygates/project_status":
                        Assert.Equal("?analysisId=analysis", query);
                        return JsonSerializer.Serialize(new { projectStatus = new { status = fault == "not-ready" ? null : fault == "gate" ? "ERROR" : "OK" } });
                    case "/api/qualitygates/get_by_project":
                        return """{"qualityGate":{"id":"gate"}}""";
                    case "/api/issues/search":
                        Assert.Contains(isPr ? "pullRequest=7" : "branch=main", query);
                        return JsonSerializer.Serialize(new { total = fault == "issues" ? 1 : 0 });
                    default: throw new InvalidOperationException(uri.AbsolutePath);
                }
            }

            using var client = new HttpClient(new Api(Response, fault == "not-found" ? "/api/measures/component" : ""));
            const string name = "analysis.json";
            string evidence = Path.Combine(directory.FullName, name);
            bool measured = fault is "measured" or "missing-new-duplication";
            Counts? newCode = isPr ? measured ? new Counts(3, 0, 2, 0) : new Counts(0, 0, 0, 0) : null;
            void Read() => SonarAnalysis.ReadEvidence(client, "fixture", new SonarScope(Revision, pr, "", "", ""),
                new ScannerResult(directory.FullName, "task", new Counts(3, 0, 2, 0), newCode),
                _ => throw new InvalidOperationException());
            if (fault.Length == 0 || fault is "measured" or "docs-only")
            {
                Read();
                using var output = JsonDocument.Parse(File.ReadAllText(evidence));
                Assert.Equal("analysis", output.RootElement.GetProperty("analysisId").GetString());
                Assert.Equal(3, output.RootElement.GetProperty("overall").GetProperty("imported").GetProperty("Lines").GetInt32());
                if (isPr)
                {
                    Assert.Equal(!measured, output.RootElement.GetProperty("newCode").GetProperty("noMeasurableConditions").GetBoolean());
                    Assert.Equal(!measured, output.RootElement.GetProperty("newCode").GetProperty("noMeasurableLines").GetBoolean());
                }
            }
            else
            {
                string expected = fault switch
                {
                    "duplication" => "duplicated_lines outside acceptance",
                    "missing-new-duplication" => "new_duplicated_lines outside acceptance",
                    "missing-rating" => "sqale_rating outside acceptance",
                    "missing" => "did not return coverage metric conditions_to_cover",
                    "fraction" or "negative" => "did not return an integer counter",
                    "not-ready" => "Sonar did not return status",
                    "gate" or "issues" => "quality gate not OK or unresolved issues",
                    "revision" or "analysis" => "differs from checkout",
                    "changed" => "scope changed",
                    _ => "HTTP 404",
                };
                Assert.Contains(expected, Assert.Throws<InvalidDataException>(Read).Message);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static string Measures(bool pr, string fault)
    {
        var metrics = new List<object>();
        void Add(string metric, string value) => metrics.Add(new { metric, value });
        Add("lines_to_cover", fault == "fraction" ? "3.5" : "3");
        Add("uncovered_lines", fault == "negative" ? "-1" : "0");
        if (fault != "missing")
            Add("conditions_to_cover", "2");
        Add("uncovered_conditions", "0");
        if (fault is "measured" or "missing-new-duplication")
        {
            metrics.Add(new { metric = "new_lines_to_cover", period = new { index = 1, value = "3" } });
            metrics.Add(new { metric = "new_conditions_to_cover", period = new { index = 1, value = "2" } });
        }
        foreach (string name in new[] { "bugs", "vulnerabilities", "code_smells", "security_hotspots", "duplicated_lines",
            "reliability_rating", "security_rating", "security_review_rating", "sqale_rating" })
        {
            if (name == "sqale_rating" && fault == "missing-rating")
                continue;
            string value = name.EndsWith("_rating", StringComparison.Ordinal) ? "1.0" : "0";
            Add(name, name == "duplicated_lines" && fault == "duplication" ? "4" : value);
            if (pr && !(name == "duplicated_lines" && fault is ("docs-only" or "missing-new-duplication")))
            {
                string metric = name == "sqale_rating" ? "new_maintainability_rating" : $"new_{name}";
                metrics.Add(new { metric, periods = new[] { new { index = 1, value } } });
            }
        }
        return JsonSerializer.Serialize(new { component = new { measures = metrics } });
    }

    internal static HttpMessageHandler MainAnalysisApi(string revision) => new Api(message => message.RequestUri!.AbsolutePath switch
    {
        "/api/ce/task" => """{"task":{"status":"SUCCESS","id":"task","componentKey":"CFcon-CH_wavelab-mcp","pullRequest":null,"analysisId":"analysis"}}""",
        "/api/project_analyses/search" => JsonSerializer.Serialize(new { analyses = new[] { new { key = "analysis", revision } } }),
        "/api/measures/component" => Measures(false, ""),
        "/api/qualitygates/project_status" => """{"projectStatus":{"status":"OK"}}""",
        "/api/qualitygates/get_by_project" => """{"qualityGate":{"id":"gate"}}""",
        "/api/issues/search" => """{"total":0}""",
        _ => throw new InvalidOperationException(),
    });

    private sealed class Api(Func<HttpRequestMessage, string> read, string notFound = "") : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.AbsolutePath == notFound ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(read(request)) };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }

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

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 0)]
    [InlineData(3, 2)]
    public void AcceptsMatchingNewCodeEvenWithoutACondition(int lines, int conditions)
    {
        var raw = new Counts(lines, 0, conditions, 0);
        Assert.Null(Record.Exception(() => SonarAnalysis.RequireCoverage(raw, raw, "new_")));
    }

    [Fact]
    public void DisallowsZeroDenominatorForOverallCode()
    {
        var raw = new Counts(3, 0, 0, 0);
        Assert.Contains("zero denominator", Assert.Throws<InvalidDataException>(() =>
            SonarAnalysis.RequireCoverage(raw, raw, "")).Message);
    }

    [Fact]
    public void OverallSonarCountersMustIncludeExecutableLinesEvenWhenConditionCountsMatch()
    {
        var counts = new Counts(0, 0, 2, 0);
        Assert.Contains("zero denominator", Assert.Throws<InvalidDataException>(() =>
            SonarAnalysis.RequireCoverage(counts, counts, "")).Message);
    }

    [Fact]
    public void RefusesNonzeroRawMeasureMissingInNewCode()
    {
        var raw = new Counts(3, 0, 2, 0);
        var imported = SonarAnalysis.ReadCounts(new Dictionary<string, int> { ["new_lines_to_cover"] = 3 }, "new_");
        Assert.Contains("disagree", Assert.Throws<InvalidDataException>(() =>
            SonarAnalysis.RequireCoverage(raw, imported, "new_")).Message);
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
