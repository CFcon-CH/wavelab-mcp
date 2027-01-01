using WaveLab.Gate;

namespace WaveLab.Gate.Tests;

public sealed class ProjectInventoryTests
{
    [Fact]
    public void DiscoveryDoesNotRequireSolutionMembership()
    {
        var projects = ProjectInventory.Discover([
            "tools/probe/Probe.csproj", "tools/probe/Probe.cs",
            "tests/Probe.Tests/Probe.Tests.csproj", "tests/Probe.Tests/ProbeTests.cs",
            "tests/Windows.Tests/Windows.Tests.csproj", "tests/Windows.Tests/WindowsTests.cs",
        ]);
        Assert.Equal(["tools/probe/Probe.cs"], projects.Single(p => p.Path.EndsWith("Probe.csproj")).Sources);
        Assert.True(projects.Single(p => p.Path.EndsWith("Probe.Tests.csproj")).Test);
        Assert.False(projects.Single(p => p.Windows).RunsOn("ubuntu-24.04"));
        Assert.True(projects.Single(p => p.Windows).RunsOn("windows-2025"));
    }

    [Theory]
    [InlineData("ubuntu-24.04")]
    [InlineData("macos-15")]
    [InlineData("windows-2025")]
    public void OffSolutionAppAndTestsRunOnEachRunner(string runner)
    {
        var projects = ProjectInventory.Discover([
            "src/App/App.csproj", "src/App/App.cs",
            "tests/App.Tests/App.Tests.csproj", "tests/App.Tests/AppTests.cs",
            "src/Windows/Windows.csproj", "src/Windows/Windows.cs",
        ]);
        Assert.Equal(3, projects.Length);
        Assert.All(projects, project => Assert.True(project.RunsOn(runner), $"{project.Path} must run on {runner}."));
    }

    [Fact]
    public void ATrackedSourceNeedsAnOwner() => Assert.Throws<InvalidDataException>(() =>
        ProjectInventory.Discover(["src/unowned.cs"]));
}
