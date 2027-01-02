using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using Avalonia;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.LoudnessAccess;
using WaveLab.Mcp.Windows.Profile;

[assembly: InternalsVisibleTo("App.Tests")]

namespace WaveLab.Mcp.App;

internal static class Program
{
    /// <summary>The uninstaller calls the program with this and the file for the report. The name also stands in setup.iss.</summary>
    internal const string RemoveClientsSwitch = "--remove-clients";

    [STAThread]
    internal static int Main(string[] args)
    {
        if (args is [RemoveClientsSwitch, var report])
            return RemoveClients(new ClientSetup(ClientPlace.ForThisComputer()), report);
        using var mark = RunningMark.Hold();
        var parts = HostParts.ForThisComputer();
        FolderChoice? folders = null;
        if (OperatingSystem.IsWindows())
        {
            folders = new FolderChoice(FolderChoice.FileForThisUser, LoudnessFileAccess.Choose);
            var connection = WaveLabConnection.ForThisComputer(parts.Clock);
            parts = ForWindows(parts, folders, connection.Profile, connection.Factory);
        }
        return Run(new BridgeHost(parts), AppBuilderDesktopExtensions.UsePlatformDetect, args, folders);
    }

    /// <summary>
    /// The window offers the permission to read, because the client has accepted that a loss of proof and journal together stays
    /// unnoticed. This was decided for Windows only. The permission alone reaches nothing, see <see cref="WithConnection"/>.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static HostParts ForWindows(HostParts parts, FolderChoice folders, ConnectionProfile profile,
        Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure)>? factory) =>
        WithConnection(WithMeasuring(parts, folders), profile, factory) with { ReadingUnlocked = true };

    /// <summary>File access and switch follow the same choice.</summary>
    [SupportedOSPlatform("windows")]
    internal static HostParts WithMeasuring(HostParts parts, FolderChoice folders) =>
        parts with { AudioFiles = new LoudnessFileAccess(folders), Measuring = folders };

    internal static HostParts WithConnection(HostParts parts, ConnectionProfile profile,
        Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure)>? factory) =>
        ConnectionTools.RegisterLifecycle(parts, profile.Block, factory);

    /// <summary>The bridge runs exactly as long as the user interface, whatever ends it.</summary>
    /// <param name="folders">Null: this computer cannot measure, and the window does not mention it.</param>
    internal static int Run(IBridgeHost host, Func<AppBuilder, AppBuilder> usePlatform, string[] args, FolderChoice? folders = null)
    {
        try
        {
            return usePlatform(AppBuilder.Configure(() => new BridgeApp(host, folders))).StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            host.StopAsync().GetAwaiter().GetResult();
        }
    }

    internal static int RemoveClients(ClientSetup setup, string report)
    {
        // A report that cannot be written fails here, before anything is changed.
        File.WriteAllText(report, "");
        // The uninstaller recognises UTF-8 by its mark at the beginning.
        File.WriteAllText(report, setup.RemoveAllAsync().GetAwaiter().GetResult(), Encoding.UTF8);
        return 0;
    }
}
