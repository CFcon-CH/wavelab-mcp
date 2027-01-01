using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace WaveLab.Mcp.S3Probe;

// Deliberately not in the app or its COM host. No other test command can invoke this member.
internal static class NativeQuit
{
    public static void Invoke(nint proxy)
    {
        const int invokeSlot = 6;
        const int quitMember = 3;
        const ushort dispatchMethod = 1;
        var invoke = Marshal.GetDelegateForFunctionPointer<InvokeCall>(
            Marshal.ReadIntPtr(Marshal.ReadIntPtr(proxy), invokeSlot * IntPtr.Size));
        var arguments = new DISPPARAMS();
        int hr = invoke(proxy, quitMember, Guid.Empty, 0, dispatchMethod, ref arguments, 0, 0, 0);
        if (hr != 0)
            throw new COMException("Quit did not return S_OK.", hr);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int InvokeCall(nint self, int member, in Guid iid, uint locale, ushort flags, ref DISPPARAMS args,
        nint result, nint exception, nint argumentError);
}
