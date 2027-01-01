using System.Runtime.CompilerServices;
using System.Text;
using Avalonia;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.BuildInfo;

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
        // Reading stays locked: HostParts.ReadingUnlocked is not set here before the client has decided.
        var host = new BridgeHost(HostParts.ForThisComputer());
        return Run(host, AppBuilderDesktopExtensions.UsePlatformDetect, args);
    }

    /// <summary>The bridge runs exactly as long as the user interface, whatever ends it.</summary>
    internal static int Run(IBridgeHost host, Func<AppBuilder, AppBuilder> usePlatform, string[] args)
    {
        try
        {
            return usePlatform(AppBuilder.Configure(() => new BridgeApp(host))).StartWithClassicDesktopLifetime(args);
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
