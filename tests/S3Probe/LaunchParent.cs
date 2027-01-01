using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.S3Probe;

[SupportedOSPlatform("windows")]
internal static class LaunchParent
{
    private const uint ProcessSnapshot = 2;
    private const uint Connect = 1;
    private const uint QueryStatus = 4;
    private const uint Running = 4;
    private static readonly nint Kernel = Load("kernel32.dll");
    private static readonly nint Services = Load("advapi32.dll");
    private static readonly SnapshotCall Snapshot = Bind<SnapshotCall>(Kernel, "CreateToolhelp32Snapshot");
    private static readonly ProcessCall First = Bind<ProcessCall>(Kernel, "Process32FirstW");
    private static readonly ProcessCall Next = Bind<ProcessCall>(Kernel, "Process32NextW");
    private static readonly ManagerCall OpenManager = Bind<ManagerCall>(Services, "OpenSCManagerW");
    private static readonly ServiceCall OpenService = Bind<ServiceCall>(Services, "OpenServiceW");
    private static readonly StatusCall Status = Bind<StatusCall>(Services, "QueryServiceStatusEx");
    private static readonly CloseCall CloseService = Bind<CloseCall>(Services, "CloseServiceHandle");

    public static bool IsDcomLaunch(int pid)
    {
        try
        {
            using var manager = OpenManager(0, 0, Connect);
            if (manager.IsInvalid)
                return false;
            using var service = OpenService(manager, "DcomLaunch", QueryStatus);
            if (service.IsInvalid || !Status(service, 0, out var status, (uint)Marshal.SizeOf<ServiceStatus>(), out _)
                || status.State != Running || status.Pid == 0 || ParentOf(pid) != status.Pid)
                return false;
            using var parent = Process.GetProcessById((int)status.Pid);
            using var child = Process.GetProcessById(pid);
            return string.Equals(parent.ProcessName, "svchost", StringComparison.OrdinalIgnoreCase)
                && parent.StartTime < child.StartTime && !parent.HasExited;
        }
        catch (Exception error) when (error is Win32Exception or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static uint? ParentOf(int pid)
    {
        using var snapshot = Snapshot(ProcessSnapshot, 0);
        if (snapshot.IsInvalid)
            return null;
        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
        for (bool found = First(snapshot, ref entry); found; found = Next(snapshot, ref entry))
        {
            if (entry.Pid == pid)
                return entry.Parent;
        }
        return null;
    }

    private static nint Load(string name) => NativeLibrary.Load(name, typeof(LaunchParent).Assembly, DllImportSearchPath.System32);
    private static T Bind<T>(nint module, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module, name));

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public nuint DefaultHeap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint Type, State, Controls, Win32Exit, ServiceExit, Checkpoint, WaitHint, Pid, Flags;
    }

    private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => CloseService(handle);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate SafeFileHandle SnapshotCall(uint flags, uint pid);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate bool ProcessCall(SafeFileHandle snapshot, ref ProcessEntry entry);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate ServiceHandle ManagerCall(nint machine, nint database, uint rights);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate ServiceHandle ServiceCall(ServiceHandle manager, string name, uint rights);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate bool StatusCall(ServiceHandle service, int level, out ServiceStatus status, uint size, out uint needed);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate bool CloseCall(nint service);
}
