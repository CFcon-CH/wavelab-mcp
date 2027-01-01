using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

internal static class ChildRoles
{
    public const string Client = "--s3-com-probe-client";
    private const string Server = "--s3-com-probe-server";
    private const int WaitMilliseconds = 10_000;
    private const uint Sta = 2;
    private const uint Mta = 0;

    // Use an entry point, not a module initializer: COM invokes the factory on RPC threads.
    private static int Main(string[] args) => args switch
    {
        [Client, var report] => RunClient(report),
        [Server, var id] => RunServer(Guid.Parse(id)),
        _ => 64,
    };

    private static bool IsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static int RunServer(Guid clsid)
    {
        Say($"server-admin={IsAdmin()}");
        int init = ComProbe.Initialize(Mta);
        Say(HResult("server-init", init));
        if (init < 0)
            return 1;
        try
        {
            int result = ComProbe.Register(clsid, out uint cookie);
            Say(HResult("register", result));
            if (result < 0)
                return 1;
            // EOF also lets the server exit if the probe client fails before the deliberate kill.
            Console.In.ReadLine();
            return ComProbe.Revoke(cookie) < 0 ? 1 : 0;
        }
        finally
        {
            ComProbe.Uninitialize();
        }
    }

    private static int RunClient(string report)
    {
        try
        {
            using var evidence = new StreamWriter(report) { AutoFlush = true };
            return RunClient(evidence);
        }
        catch (Exception error)
        {
            // If the report cannot be opened, the parent can still read the HRESULT from the process handle.
            return error.HResult;
        }
    }

    private static int RunClient(StreamWriter evidence)
    {
        try
        {
            bool admin = IsAdmin();
            evidence.WriteLine($"client-admin={admin}");
            if (admin)
                return 1;
            int init = ComProbe.Initialize(Sta);
            evidence.WriteLine(HResult("client-init", init));
            if (init < 0)
                return 1;
            try
            {
                return RunSta(evidence) ? 0 : 1;
            }
            finally
            {
                ComProbe.Uninitialize();
            }
        }
        catch (Exception error)
        {
            evidence.WriteLine(HResult("probe-exception", error.HResult));
            return 1;
        }
    }

    private static bool RunSta(StreamWriter evidence)
    {
        // This CLSID belongs to this execution only. No installed class or registered executable is used.
        Guid clsid = Guid.NewGuid();
        using var server = Process.Start(new ProcessStartInfo(RestrictedChild.Dotnet,
            [typeof(ChildRoles).Assembly.Location, Server, clsid.ToString("D")])
        {
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        })!;
        try
        {
            if (Read(server, evidence) != "server-admin=False")
                return false;
            if (Read(server, evidence) is not ("server-init=0x00000000" or "server-init=0x00000001"))
                return false;
            if (Read(server, evidence) != "register=0x00000000")
                return false;
            int lookup = ComProbe.Find(clsid, out nint factory);
            evidence.WriteLine(HResult("lookup", lookup));
            if (lookup < 0)
                return false;
            try
            {
                int activation = ComProbe.Create(factory, out nint instance);
                evidence.WriteLine(HResult("activate", activation));
                return activation >= 0 && ProveDisconnect(server, instance, evidence);
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
        finally
        {
            if (!server.HasExited)
            {
                server.StandardInput.Close();
                if (!server.WaitForExit(WaitMilliseconds))
                    server.Kill();
            }
        }
    }

    private static bool ProveDisconnect(Process server, nint instance, StreamWriter evidence)
    {
        try
        {
            int call = ComProbe.Ping(instance);
            evidence.WriteLine(HResult("call", call));
            if (call < 0 || Read(server, evidence) != "factory-entered" || Read(server, evidence) != "server-ping")
                return false;

            server.Kill();
            if (!server.WaitForExit(WaitMilliseconds))
                return false;
            int disconnected = ComProbe.Ping(instance);
            evidence.WriteLine(HResult("disconnect", disconnected));
            return unchecked((uint)disconnected) is 0x80010108 or 0x80010007 or 0x80010012 or 0x800706ba or 0x800706be or 0x800706bf;
        }
        finally
        {
            Marshal.Release(instance);
        }
    }

    private static string? Read(Process server, StreamWriter evidence)
    {
        string? line = server.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMilliseconds(WaitMilliseconds)).GetAwaiter().GetResult();
        evidence.WriteLine(line ?? "server-eof");
        return line;
    }

    private static string HResult(string operation, int value) => $"{operation}=0x{value:X8}";

    private static void Say(string text)
    {
        Console.WriteLine(text);
        Console.Out.Flush();
    }
}
