using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.ComHost;

internal static class ProcessNative
{
    private const uint SynchronizeAndQuery = 0x00101000; // SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION
    private const uint DuplicateSameAccess = 2;
    private static readonly nint Kernel = Load("kernel32.dll");
    private static readonly nint User = Load("user32.dll");
    private static readonly OpenCall Open = Bind<OpenCall>(Kernel, "OpenProcess");
    private static readonly IdCall GetId = Bind<IdCall>(Kernel, "GetProcessId");
    private static readonly TimesCall GetTimes = Bind<TimesCall>(Kernel, "GetProcessTimes");
    private static readonly PathCall GetPath = Bind<PathCall>(Kernel, "QueryFullProcessImageNameW");
    private static readonly WaitCall Wait = Bind<WaitCall>(Kernel, "WaitForSingleObject");
    private static readonly DuplicateCall Duplicate = Bind<DuplicateCall>(Kernel, "DuplicateHandle");
    private static readonly ProcessWindows Windows = new(
        Bind<ProcessWindows.SessionCall>(Kernel, "ProcessIdToSessionId"),
        Bind<ProcessWindows.EnumWindowsCall>(User, "EnumWindows"),
        Bind<ProcessWindows.WindowOwnerCall>(User, "GetWindowThreadProcessId"),
        Bind<ProcessWindows.VisibleCall>(User, "IsWindowVisible"));

    public static SafeProcessHandle OpenForObservation(int pid) => Open(SynchronizeAndQuery, 0, (uint)pid);

    public static SafeProcessHandle OpenForProof(int pid)
    {
        var handle = OpenForObservation(pid);
        if (!handle.IsInvalid)
            return handle;
        int error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    public static bool Matches(SafeProcessHandle handle, ProcessStamp stamp)
        => Matches(handle, stamp, GetId, GetTimes, GetPath);

    internal static bool Matches(SafeProcessHandle handle, ProcessStamp stamp, IdCall id, TimesCall times, PathCall path)
        => CheckIdentity(handle, stamp, id, times, path) is null && Poll(handle) == ProcessWait.Running;

    public static StartProofFailure? CheckIdentity(SafeProcessHandle handle, ProcessStamp stamp)
        => CheckIdentity(handle, stamp, GetId, GetTimes, GetPath);

    internal static StartProofFailure? CheckIdentity(SafeProcessHandle handle, ProcessStamp stamp, IdCall id, TimesCall times, PathCall path)
    {
        uint observedId = id(handle);
        if (observedId == 0)
            return Unreadable();
        if (observedId != (uint)stamp.Id)
            return new(StartProofStep.ProcessHandle, StartProofStatus.Conflict);
        if (times(handle, out long created, out _, out _, out _) == 0)
            return Unreadable();
        if (created != stamp.Started.ToFileTimeUtc())
            return new(StartProofStep.ProcessHandle, StartProofStatus.Conflict);
        var buffer = new char[32768];
        uint length = (uint)buffer.Length;
        if (path(handle, 0, buffer, ref length) == 0)
            return Unreadable();
        return MemoryExtensions.Equals(buffer.AsSpan(0, (int)length), stamp.Path.AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? null : new(StartProofStep.ProcessHandle, StartProofStatus.Conflict);
    }

    private static StartProofFailure Unreadable() => new(StartProofStep.ProcessHandle, StartProofStatus.Unavailable, Marshal.GetHRForLastWin32Error());

    public static StartProofFailure? CheckRunning(SafeProcessHandle handle) => Poll(handle) switch
    {
        ProcessWait.Running => null,
        ProcessWait.Exited => new(StartProofStep.ProcessHandle, StartProofStatus.Exited),
        _ => Unreadable(),
    };

    public static ProcessWait Poll(SafeProcessHandle handle) => Wait(handle, 0) switch
    {
        0 => ProcessWait.Exited, // WAIT_OBJECT_0
        258 => ProcessWait.Running, // WAIT_TIMEOUT
        _ => ProcessWait.Unknown,
    };

    public static SafeProcessHandle? Copy(SafeProcessHandle original, out int? hr)
    {
        nint current = -1; // GetCurrentProcess pseudo-handle, never closed.
        hr = null;
        if (Duplicate(current, original, current, out var copy, 0, 0, DuplicateSameAccess) != 0)
            return copy;
        hr = Marshal.GetHRForLastWin32Error();
        copy.Dispose();
        return null;
    }

    public static WaveLabProcessState ReadWindowState(int pid) => Windows.Read((uint)pid, (uint)Environment.ProcessId);

    private static nint Load(string dll) => NativeLibrary.Load(dll, typeof(ProcessNative).Assembly, DllImportSearchPath.System32);
    private static T Bind<T>(nint dll, string export) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(dll, export));

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    private delegate SafeProcessHandle OpenCall(uint access, int inherit, uint pid);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    internal delegate uint IdCall(SafeProcessHandle process);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    internal delegate int TimesCall(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
    internal delegate int PathCall(SafeProcessHandle process, uint flags,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] path, ref uint length);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    private delegate uint WaitCall(SafeProcessHandle process, uint milliseconds);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    private delegate int DuplicateCall(nint source, SafeProcessHandle process, nint target, out SafeProcessHandle duplicate,
        uint access, int inherit, uint options);
}

internal enum ProcessWait { Unknown, Running, Exited }
