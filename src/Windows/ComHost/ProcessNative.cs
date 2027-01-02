using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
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
    private static readonly EnumWindowsCall EnumWindows = Bind<EnumWindowsCall>(User, "EnumWindows");
    private static readonly WindowOwnerCall WindowOwner = Bind<WindowOwnerCall>(User, "GetWindowThreadProcessId");
    private static readonly VisibleCall WindowVisible = Bind<VisibleCall>(User, "IsWindowVisible");
    private static readonly SessionCall ProcessSession = Bind<SessionCall>(Kernel, "ProcessIdToSessionId");

    public static SafeProcessHandle OpenForObservation(int pid) => Open(SynchronizeAndQuery, 0, (uint)pid);

    public static bool Matches(SafeProcessHandle handle, ProcessStamp stamp)
    {
        if (GetId(handle) != (uint)stamp.Id || GetTimes(handle, out long created, out _, out _, out _) == 0
            || created != stamp.Started.ToFileTimeUtc())
            return false;
        var buffer = new char[32768];
        uint length = (uint)buffer.Length;
        return GetPath(handle, 0, buffer, ref length) != 0
            && MemoryExtensions.Equals(buffer.AsSpan(0, (int)length), stamp.Path.AsSpan(), StringComparison.OrdinalIgnoreCase)
            && Poll(handle) == ProcessWait.Running;
    }

    public static ProcessWait Poll(SafeProcessHandle handle) => Wait(handle, 0) switch
    {
        0 => ProcessWait.Exited, // WAIT_OBJECT_0
        258 => ProcessWait.Running, // WAIT_TIMEOUT
        _ => ProcessWait.Unknown,
    };

    public static SafeProcessHandle? Copy(SafeProcessHandle original)
    {
        nint current = -1; // GetCurrentProcess pseudo-handle, never closed.
        if (Duplicate(current, original, current, out var copy, 0, 0, DuplicateSameAccess) != 0)
            return copy;
        copy?.Dispose();
        return null;
    }

    public static WaveLabProcessState ReadWindowState(int pid)
    {
        // A window census from a different logon session cannot prove that this process is hidden.
        if (ProcessSession((uint)pid, out uint target) == 0
            || ProcessSession((uint)Environment.ProcessId, out uint current) == 0 || target != current)
            return WaveLabProcessState.Unknown;
        bool visible = false;
        int Observe(nint window, nint _)
        {
            if (WindowOwner(window, out uint owner) != 0 && owner == (uint)pid && WindowVisible(window) != 0)
                visible = true;
            return 1; // Do not conflate an early stop with failure of EnumWindows.
        }
        if (EnumWindows(Observe, 0) == 0)
            return WaveLabProcessState.Unknown;
        return visible ? WaveLabProcessState.Visible : WaveLabProcessState.Hidden;
    }

    private static nint Load(string dll) => NativeLibrary.Load(dll, typeof(ProcessNative).Assembly, DllImportSearchPath.System32);
    private static T Bind<T>(nint dll, string export) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(dll, export));

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate SafeProcessHandle OpenCall(uint access, int inherit, uint pid);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint IdCall(SafeProcessHandle process);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int TimesCall(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate int PathCall(SafeProcessHandle process, uint flags,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] path, ref uint length);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint WaitCall(SafeProcessHandle process, uint milliseconds);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int DuplicateCall(nint source, SafeProcessHandle process, nint target, out SafeProcessHandle duplicate,
        uint access, int inherit, uint options);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int EnumWindowsCall(WindowCallback callback, nint data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int WindowCallback(nint window, nint data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint WindowOwnerCall(nint window, out uint pid);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int VisibleCall(nint window);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int SessionCall(uint pid, out uint session);
}

internal enum ProcessWait { Unknown, Running, Exited }
