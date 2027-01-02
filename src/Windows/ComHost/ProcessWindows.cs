using System.Runtime.InteropServices;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.ComHost;

internal sealed class ProcessWindows(ProcessWindows.SessionCall session, ProcessWindows.EnumWindowsCall enumerate,
    ProcessWindows.WindowOwnerCall ownerOf, ProcessWindows.VisibleCall isVisible)
{
    public WaveLabProcessState Read(uint pid, uint observer)
    {
        // A census from the wrong login session cannot prove that the process is hidden.
        if (session(pid, out uint target) == 0 || session(observer, out uint current) == 0 || target != current)
            return WaveLabProcessState.Unknown;
        bool visible = false;
        int Observe(nint window, nint _)
        {
            if (ownerOf(window, out uint owner) != 0 && owner == pid && isVisible(window) != 0)
                visible = true;
            return 1; // Don't conflate early cancellation with failure of EnumWindows.
        }
        if (enumerate(Observe, 0) == 0)
            return WaveLabProcessState.Unknown;
        return visible ? WaveLabProcessState.Visible : WaveLabProcessState.Hidden;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int EnumWindowsCall(WindowCallback callback, nint data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int WindowCallback(nint window, nint data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate uint WindowOwnerCall(nint window, out uint pid);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int VisibleCall(nint window);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int SessionCall(uint pid, out uint session);
}
