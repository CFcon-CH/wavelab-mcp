using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Contracts.BuildInfo;

/// <summary>Bridge identity for the session status response.</summary>
public sealed record BridgeBuildInfo(string Version, string Platform)
{
    public static BridgeBuildInfo Current => ForPlatform(OperatingSystem.IsWindows(), RuntimeInformation.ProcessArchitecture);

    public static BridgeBuildInfo ForPlatform(bool windows, Architecture architecture) =>
        ForPlatform(windows && architecture == Architecture.X64);

    public static BridgeBuildInfo ForPlatform(bool isWindowsX64) => new(
        typeof(BridgeBuildInfo).Assembly.GetName().Version!.ToString(),
        isWindowsX64 ? "windows-x64" : RuntimeInformation.ProcessArchitecture == Architecture.Wasm ? "wasm" : "unsupported");
}
