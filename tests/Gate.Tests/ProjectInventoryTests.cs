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
            "src/Windows/Windows.csproj", "src/Windows/Windows.cs",
        ]);
        Assert.Equal(["tools/probe/Probe.cs"], projects.Single(p => p.Path.EndsWith("Probe.csproj")).Sources);
        Assert.True(projects.Single(p => p.Path.EndsWith("Probe.Tests.csproj")).Test);
        Assert.False(projects.Single(p => p.Windows).RunsOn("ubuntu-24.04"));
        Assert.True(projects.Single(p => p.Windows).RunsOn("windows-2025"));
    }

    [Fact]
    public void ATrackedSourceNeedsAnOwner() => Assert.Throws<InvalidDataException>(() =>
        ProjectInventory.Discover(["src/unowned.cs"]));
}
