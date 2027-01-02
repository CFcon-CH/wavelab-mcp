using System.Diagnostics;
using System.Runtime.InteropServices;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

internal static class ChildRoles
{
    private const string Server = "--s3-com-probe-server";

    // Use an entry point, not a module initializer: COM invokes the factory on RPC threads.
    private static int Main(string[] args) => args is [Server, var id, var mode]
        ? StartServerApartment(Guid.Parse(id), Enum.Parse<ProbeMode>(mode)) : 64;

    private static int StartServerApartment(Guid clsid, ProbeMode mode)
    {
        if (mode != ProbeMode.CallbackSta)
            return RunServer(clsid, mode);
        int exitCode = 1;
        var thread = new Thread(() => exitCode = RunServer(clsid, mode));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return exitCode;
    }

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
        bool sta = mode == ProbeMode.CallbackSta;
        int init = ComProbe.Initialize(sta ? 2u : 0u);
        Say(HResult("server-init", init));
        if (init < 0)
            return 1;
        try
        {
            int result = ComProbe.Register(clsid, mode, out uint cookie);
            Say(HResult("register", result));
            if (result < 0)
                return 1;
            if (sta)
                Say($"server-apartment={ComProbe.ApartmentType()}");
            // EOF lets the server exit if the test fails before the deliberate kill.
            if (sta)
                PumpUntilInputCloses();
            else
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

    private static void PumpUntilInputCloses()
    {
        using var stop = new AutoResetEvent(false);
        var input = new Thread(() =>
        {
            Console.In.ReadLine();
            stop.Set();
        }) { IsBackground = true };
        input.Start();
        StaMessageLoop.Run(stop, () => false);
        input.Join();
    }

    public static string HResult(string operation, int value) => $"{operation}=0x{value:X8}";

    private static void Say(string text)
    {
        Console.WriteLine(text);
        Console.Out.Flush();
    }
}
