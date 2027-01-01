using System.Runtime.CompilerServices;
using Avalonia;
using WaveLab.Mcp.Bridge.Composition;

[assembly: InternalsVisibleTo("App.Tests")]

namespace WaveLab.Mcp.App;

internal static class Program
{
    [STAThread]
    internal static int Main(string[] args)
    {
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
}
