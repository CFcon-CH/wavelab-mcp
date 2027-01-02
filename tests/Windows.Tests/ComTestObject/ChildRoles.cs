using System.Diagnostics;
using System.Runtime.InteropServices;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

internal static class ChildRoles
{
    private const string Server = "--s3-com-probe-server";

    // Use an entry point, not a module initializer: COM invokes the factory on RPC threads.
    private static int Main(string[] args) => args switch
    {
        [Server, var id, var mode] => StartServerApartment(Guid.Parse(id), Enum.Parse<ProbeMode>(mode)),
        [Server, var id, var mode, "--visible"] => RunServer(Guid.Parse(id), Enum.Parse<ProbeMode>(mode), showWindow: true),
        ["--r3-idle-probe"] => WaitForInput(),
        _ => 64,
    };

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

    public static Process StartServer(Guid clsid, ProbeMode mode, string? appHost = null, bool showWindow = false)
    {
        string[] role = [Server, clsid.ToString("D"), mode.ToString()];
        if (showWindow)
            role = [.. role, "--visible"];
        return StartChild(role, appHost);
    }

    internal static Process StartIdle() => StartChild(["--r3-idle-probe"], null);

    private static int WaitForInput()
    {
        Say("idle-ready");
        Console.In.ReadLine();
        return 0;
    }

    private static Process StartChild(string[] role, string? appHost)
    {
        string dotnet = Path.GetFullPath("../../../dotnet.exe", RuntimeEnvironment.GetRuntimeDirectory());
        return Process.Start(new ProcessStartInfo(appHost ?? dotnet, appHost is null ? [typeof(ChildRoles).Assembly.Location, .. role] : role)
        {
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        })!;
    }

    private static int RunServer(Guid clsid, ProbeMode mode, bool showWindow = false)
    {
        bool sta = mode == ProbeMode.CallbackSta;
        int init = ComProbe.Initialize(sta ? 2u : 0u);
        Say(HResult("server-init", init));
        if (init < 0)
            return 1;
        try
        {
            if (showWindow)
                CreateVisibleWindow();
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

    private static void CreateVisibleWindow()
    {
        nint user = NativeLibrary.Load("user32.dll", typeof(ChildRoles).Assembly, DllImportSearchPath.System32);
        var create = Marshal.GetDelegateForFunctionPointer<CreateWindow>(NativeLibrary.GetExport(user, "CreateWindowExW"));
        // A top-level STATIC owned by this COM child, not a console window owned by conhost.
        if (create(0x08000080, "STATIC", "COM process proof fixture", 0x90000000, 0, 0, 32, 32, 0, 0, 0, 0) == 0)
            throw new InvalidOperationException("Could not create the fixture window.");
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate nint CreateWindow(uint extendedStyle, string windowClass, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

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
