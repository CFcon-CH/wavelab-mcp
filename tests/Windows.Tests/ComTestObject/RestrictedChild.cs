using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

internal static class RestrictedChild
{
    private const uint DisableMaxPrivilege = 1;
    private const uint CreateNoWindow = 0x08000000;
    private const uint WaitMilliseconds = 45_000;
    private const uint WaitTimeout = 258;
    private static readonly nint Advapi = NativeLibrary.Load("advapi32.dll", typeof(RestrictedChild).Assembly, DllImportSearchPath.System32);
    private static readonly nint Kernel = NativeLibrary.Load("kernel32.dll", typeof(RestrictedChild).Assembly, DllImportSearchPath.System32);

    public static string Dotnet => Path.GetFullPath("../../../dotnet.exe", RuntimeEnvironment.GetRuntimeDirectory());

    public static int Run(string report)
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate | TokenAccessLevels.AssignPrimary);
        using var token = Restrict(identity.AccessToken);
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var command = new StringBuilder($"\"{Dotnet}\" \"{typeof(ChildRoles).Assembly.Location}\" {ChildRoles.Client} \"{report}\"");
        Require(Export<CreateProcessCall>(Advapi, "CreateProcessAsUserW")(
            token, Dotnet, command, 0, 0, false, CreateNoWindow, 0, null, ref startup, out var started));
        using var process = new SafeProcessHandle(started.Process, true);
        using var thread = new SafeWaitHandle(started.Thread, true);
        uint wait = Export<WaitCall>(Kernel, "WaitForSingleObject")(process, WaitMilliseconds);
        if (wait == WaitTimeout)
        {
            // Only the test client started above. Its server sees EOF on the private control pipe.
            Require(Export<TerminateCall>(Kernel, "TerminateProcess")(process, 1));
            Require(Export<WaitCall>(Kernel, "WaitForSingleObject")(process, WaitMilliseconds) == 0);
            throw new TimeoutException("The restricted COM probe did not exit.");
        }
        Require(wait == 0);
        Require(Export<ExitCodeCall>(Kernel, "GetExitCodeProcess")(process, out int code));
        return code;
    }

    private static SafeAccessTokenHandle Restrict(SafeAccessTokenHandle original)
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        byte[] bytes = new byte[administrators.BinaryLength];
        administrators.GetBinaryForm(bytes, 0);
        nint sid = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, sid, bytes.Length);
            var deny = new SidAndAttributes { Sid = sid };
            Require(Export<RestrictCall>(Advapi, "CreateRestrictedToken")(
                original, DisableMaxPrivilege, 1, ref deny, 0, 0, 0, 0, out var token));
            return token;
        }
        finally
        {
            Marshal.FreeHGlobal(sid);
        }
    }

    private static T Export<T>(nint library, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

    private static void Require(bool ok)
    {
        if (!ok)
        {
            int error = Marshal.GetLastPInvokeError();
            throw new Win32Exception(error, $"Could not run the restricted COM probe (Win32 {error}).");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public nint Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, ReservedSize;
        public nint ReservedPointer, StandardInput, StandardOutput, StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool RestrictCall(SafeAccessTokenHandle original, uint flags, uint denyCount, ref SidAndAttributes deny,
        uint deleteCount, nint delete, uint restrictCount, nint restrict, out SafeAccessTokenHandle token);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool CreateProcessCall(SafeAccessTokenHandle token, string application, StringBuilder command,
        nint processAttributes, nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint flags,
        nint environment, string? directory, ref StartupInfo startup, out ProcessInfo process);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    private delegate uint WaitCall(SafeProcessHandle process, uint milliseconds);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool TerminateCall(SafeProcessHandle process, uint code);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool ExitCodeCall(SafeProcessHandle process, out int code);
}
