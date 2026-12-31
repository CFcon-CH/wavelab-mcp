using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class ExternalCallsTests
{
    [Fact]
    public void ExternalCommandReturnsOutput()
    {
        Assert.StartsWith("git version", ExternalCalls.Run("git", ["--version"]));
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
