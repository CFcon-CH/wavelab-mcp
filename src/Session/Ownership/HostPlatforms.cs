using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Session.Ownership.MacOS;
using WaveLab.Mcp.Session.Ownership.Windows;

[assembly: InternalsVisibleTo("Session.Tests")]

namespace WaveLab.Mcp.Session.Ownership;

public static class HostPlatforms
{
    /// <summary>The bridge runs on Windows and macOS only.</summary>
    public static IHostPlatform Detect()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsPlatform();
        if (OperatingSystem.IsMacOS())
            return new MacPlatform();
        throw new PlatformNotSupportedException("The bridge supports Windows and macOS.");
    }

    public static ProcessIdentity CurrentProcess()
    {
        using var process = Process.GetCurrentProcess();
        return new ProcessIdentity(process.Id, process.StartTime);
    }

    /// <summary>A system function by name. Generated interop code would need unsafe blocks in the project.</summary>
    internal static T Function<T>(string library, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(NativeLibrary.Load(library), name));
}
