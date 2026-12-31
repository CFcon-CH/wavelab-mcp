using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class ExternalCallsTests
{
    [Theory]
    [InlineData(true, "7", "dotnet-sonarscanner.exe")]
    [InlineData(false, "", "dotnet-sonarscanner")]
    public void ScanBuildsOnceBetweenThePinnedScannerBeginAndEnd(bool windows, string pr, string executable)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string evidence = Directory.CreateDirectory(Path.Combine(root.FullName, "evidence")).FullName;
            string pins = Path.Combine(root.FullName, "tools.json");
            string task = Path.Combine(evidence, "scanner", "report-task.txt");
            File.WriteAllText(pins, """{"sonarScanner":"12.2.0"}""");
            File.WriteAllText(Path.Combine(evidence, "coverage.xml"), """
                <coverage><file path="src/P.cs"><lineToCover lineNumber="1" covered="true" branchesToCover="2" coveredBranches="2" /></file></coverage>
                """);
            var order = new List<string>();
            string sha = new('1', 40);
            string Cmd(string program, string[] args, bool receivesToken)
            {
                order.Add(args[0]);
                Assert.Equal(args[0] is "begin" or "end", receivesToken);
                switch (args[0])
                {
                    case "diff":
                        Assert.Contains($"{sha}...HEAD", args);
                        Assert.Equal("src/P.cs", args[^1]);
                        return "@@ -0,0 +1 @@\n";
                    case "tool":
                        Assert.Equal("dotnet", program);
                        Assert.Contains("12.2.0", args);
                        break;
                    case "begin":
                        Assert.Equal(executable, Path.GetFileName(program));
                        Assert.Equal(pr.Length != 0, args.Contains($"/d:sonar.pullrequest.key={pr}"));
                        Assert.Contains($"/d:sonar.scm.revision={sha}", args);
                        Assert.Contains($"/d:sonar.scanner.metadataFilePath={task}", args);
                        break;
                    case "end": File.WriteAllText(task, "ceTaskId=task\n"); break;
                    default: throw new InvalidOperationException();
                }
                return "";
            }
            var result = SonarAnalysis.Scan(evidence, new SonarScope(sha, pr, "feature", "main", sha), "fixture", pins,
                windows, Cmd, () => order.Add("build"));
            Assert.Equal(pr.Length == 0 ? MainScanOrder : PrScanOrder, order);
            Assert.Equal("task", result.TaskId);
            Assert.Equal(new Counts(1, 0, 2, 0), result.Overall);
            Assert.Equal(pr.Length == 0 ? null : result.Overall, result.NewCode);
        }
        finally { root.Delete(recursive: true); }
    }

    private static readonly string[] MainScanOrder = ["tool", "begin", "build", "end"];
    private static readonly string[] PrScanOrder = ["diff", .. MainScanOrder];

    [Fact]
    public void ExternalCommandReturnsOutput()
    {
        Assert.StartsWith("git version", ExternalCalls.Run("git", ["--version"]));
        Assert.Empty(ExternalCalls.Run("git", ["--version"], scanner: true));
    }

    [Fact]
    public void OrdinaryCommandFailureShowsDiagnosticsButScannerDoesNot()
    {
        string[] arguments = ["--gate-fixture-not-a-real-git-option"];
        var normal = Assert.Throws<InvalidDataException>(() => ExternalCalls.Run("git", arguments));
        Assert.Contains("unknown option", normal.Message, StringComparison.OrdinalIgnoreCase);
        var scanner = Assert.Throws<InvalidDataException>(() => ExternalCalls.Run("git", arguments, scanner: true));
        Assert.StartsWith("sonar scanner", scanner.Message);
        Assert.DoesNotContain("unknown option", scanner.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ArgumentsAreNotParsedByAShell()
    {
        var info = ExternalCalls.StartInfo("dotnet", ["build", "a folder/file.csproj"], false);
        Assert.False(info.UseShellExecute);
        Assert.Equal("a folder/file.csproj", info.ArgumentList[1]);
        Assert.False(info.Environment.ContainsKey("SONAR_TOKEN"));
    }

    [Fact]
    public void ApiParametersAreEscapedAgainstTheFixedHost()
    {
        var uri = ExternalCalls.SonarUri("api/project_analyses/search", ("branch", "feat/a&project=other"));
        Assert.Equal("sonarcloud.io", uri.Host);
        Assert.Equal("?branch=feat%2Fa%26project%3Dother", uri.Query);
    }
}
