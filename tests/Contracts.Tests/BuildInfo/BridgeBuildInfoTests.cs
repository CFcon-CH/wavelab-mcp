using System.Runtime.InteropServices;
using WaveLab.Mcp.Contracts.BuildInfo;

namespace WaveLab.Mcp.Contracts.Tests.BuildInfo;

public sealed class BridgeBuildInfoTests
{
    [Theory]
    [InlineData(true, Architecture.X64, "windows-x64")]
    [InlineData(true, Architecture.Arm64, "unsupported")]
    [InlineData(false, Architecture.X64, "unsupported")]
    public void ReportsPlatformAndAssemblyVersion(bool windows, Architecture architecture, string platform)
    {
        var info = BridgeBuildInfo.ForPlatform(windows, architecture);
        Assert.Equal(platform, info.Platform);
        Assert.Equal(typeof(BridgeBuildInfo).Assembly.GetName().Version!.ToString(), info.Version);
    }

    [Fact]
    public void BothDisposableClonesReturnTheExpectedResult()
    {
        Assert.Equal(82, CloneControlA.Apply(7));
        Assert.Equal(82, CloneControlB.Apply(7));
    }

    [Fact]
    public void CurrentDescribesThisProcess() => Assert.Equal(
        OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "windows-x64" : "unsupported",
        BridgeBuildInfo.Current.Platform);
}
