using System.Runtime.CompilerServices;
using ModelContextProtocol.Server;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Transport.Client;

[assembly: InternalsVisibleTo("Adapter.Tests")]

namespace WaveLab.Mcp.Adapter.Host;

/// <summary>Entry point of the STDIO adapter. Standard output carries MCP only. The process ends with standard input.</summary>
internal static class Program
{
    private static async Task Main()
    {
        using var mark = RunningMark.Hold();
        await using var link = new BridgeLink(CreateClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(Console.Error));
        await using var transport = new StdioServerTransport(AdapterServer.Name);
        await AdapterServer.RunAsync(transport, link).ConfigureAwait(false);
    }

    private static BridgeClient CreateClient() => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? new BridgeClient(TimeProvider.System)
        : new BridgeClient(new NoLocalIdentity(), TimeProvider.System);
}
