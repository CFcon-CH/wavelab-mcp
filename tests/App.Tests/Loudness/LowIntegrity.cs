using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.App.Tests.Loudness;

/// <summary>
/// Starts the adapter as a program of the same user and logon with low integrity. This process lowers itself first, its child
/// inherits that. Standard input and output are passed on, so a client talks to the adapter as usual.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LowIntegrity
{
    public const string Level = "S-1-16-4096";
    public const string Report = "integrity of the adapter: ";
    private const int IntegrityLevel = 25;
    private const int IntegrityGroup = 0x20;
    private const uint QueryAndAdjustDefault = 0x8 | 0x80;

    public static int RunAdapter()
    {
        using (var self = Process.GetCurrentProcess())
            Lower(self);
        var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "Adapter.dll")]);
        start.Environment.Remove(ChildRoles.Variable);
        using var adapter = Process.Start(start)!;
        Console.Error.WriteLine(Report + Read(adapter));
        adapter.WaitForExit();
        return adapter.ExitCode;
    }

    private static void Lower(Process process)
    {
        var sid = new SecurityIdentifier(Level);
        byte[] bytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(bytes, 0);
        // The label points to the identifier, which follows directly behind it.
        int head = 2 * IntPtr.Size;
        nint label = Marshal.AllocHGlobal(head + bytes.Length);
        try
        {
            Marshal.WriteIntPtr(label, label + head);
            Marshal.WriteInt32(label, IntPtr.Size, IntegrityGroup);
            Marshal.Copy(bytes, 0, label + head, bytes.Length);
            using var token = TokenOf(process);
            Require(Bind<SetTokenInformationCall>("SetTokenInformation")(token, IntegrityLevel, label, head + bytes.Length));
        }
        finally
        {
            Marshal.FreeHGlobal(label);
        }
    }

    private static string Read(Process process)
    {
        const int size = 128;
        nint label = Marshal.AllocHGlobal(size);
        try
        {
            using var token = TokenOf(process);
            Require(Bind<GetTokenInformationCall>("GetTokenInformation")(token, IntegrityLevel, label, size, out _));
            return new SecurityIdentifier(Marshal.ReadIntPtr(label)).Value;
        }
        finally
        {
            Marshal.FreeHGlobal(label);
        }
    }

    private static SafeAccessTokenHandle TokenOf(Process process)
    {
        Require(Bind<OpenProcessTokenCall>("OpenProcessToken")(process.SafeHandle, QueryAndAdjustDefault, out var token));
        return token;
    }

    private static void Require(bool done)
    {
        if (!done)
            throw new InvalidOperationException($"Windows error {Marshal.GetLastPInvokeError()}");
    }

    private static T Bind<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(
        NativeLibrary.GetExport(NativeLibrary.Load("advapi32.dll", typeof(LowIntegrity).Assembly, DllImportSearchPath.System32), name));

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool OpenProcessTokenCall(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool SetTokenInformationCall(SafeAccessTokenHandle token, int kind, nint value, int size);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool GetTokenInformationCall(SafeAccessTokenHandle token, int kind, nint value, int size, out int needed);
}
