using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

internal static class ChildRoles
{
    private const string Server = "--s3-com-probe-server";

    // Use an entry point, not a module initializer: COM invokes the factory on RPC threads.
    private static int Main(string[] args) => args is [Server, var id, var mode]
        ? RunServer(Guid.Parse(id), Enum.Parse<ProbeMode>(mode)) : 64;

    public static Process StartServer(Guid clsid, ProbeMode mode, string? appHost = null)
    {
        string dotnet = Path.GetFullPath("../../../dotnet.exe", RuntimeEnvironment.GetRuntimeDirectory());
        string[] role = [Server, clsid.ToString("D"), mode.ToString()];
        return Process.Start(new ProcessStartInfo(appHost ?? dotnet, appHost is null ? [typeof(ChildRoles).Assembly.Location, .. role] : role)
        {
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        })!;
    }

    private static int RunServer(Guid clsid, ProbeMode mode)
    {
        int init = ComProbe.Initialize(0);
        Say(HResult("server-init", init));
        if (init < 0)
            return 1;
        try
        {
            int result = ComProbe.Register(clsid, mode, out uint cookie);
            Say(HResult("register", result));
            if (result < 0)
                return 1;
            // EOF lets the server exit if the test fails before the deliberate kill.
            Console.In.ReadLine();
            if (mode == ProbeMode.Gated)
                ComProbe.OpenGate();
            return ComProbe.Revoke(cookie) < 0 ? 1 : 0;
        }
        finally
        {
            ComProbe.Uninitialize();
        }
    }

    public static string HResult(string operation, int value) => $"{operation}=0x{value:X8}";

    private static void Say(string text)
    {
        Console.WriteLine(text);
        Console.Out.Flush();
    }
}
