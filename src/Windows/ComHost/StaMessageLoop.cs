using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.Windows.ComHost;

internal static class StaMessageLoop
{
    private const uint AllInput = 0x04FF;
    private const uint InputAvailable = 4;
    private const uint Remove = 1;
    private const uint Quit = 0x0012;
    private static readonly nint User = NativeLibrary.Load("user32.dll", typeof(StaMessageLoop).Assembly, DllImportSearchPath.System32);
    private static readonly WaitCall Wait = Bind<WaitCall>("MsgWaitForMultipleObjectsEx");
    private static readonly PeekCall Peek = Bind<PeekCall>("PeekMessageW");
    private static readonly TranslateCall Translate = Bind<TranslateCall>("TranslateMessage");
    private static readonly DispatchCall Dispatch = Bind<DispatchCall>("DispatchMessageW");

    internal static void Run(AutoResetEvent work, Func<bool> runOne)
    {
        while (WaitAndDispatch(work.SafeWaitHandle, runOne))
        {
        }
    }

    internal static bool WaitAndDispatch(SafeWaitHandle handle, Func<bool> runOne)
    {
        // The native API takes a pointer to an array, not a single SafeHandle value.
        var lease = new SafeHandleMarshaller<SafeWaitHandle>.ManagedToUnmanagedIn();
        lease.FromManaged(handle);
        try
        {
            return Wait(1, lease.ToUnmanaged(), uint.MaxValue, AllInput, InputAvailable) switch
            {
                0 => runOne(),
                1 => DispatchOne(),
                _ => throw new Win32Exception(Marshal.GetLastPInvokeError()),
            };
        }
        finally
        {
            lease.Free();
        }
    }

    internal static bool DispatchOne()
    {
        // A queue wake can be stale (for example after Windows delivers a sent message).
        if (Peek(out var message, 0, 0, 0, Remove) == 0)
            return true;
        if (message.Id == Quit)
            return false;
        _ = Translate(message);
        _ = Dispatch(message);
        return true;
    }

    private static T Bind<T>(string export) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(User, export));

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    private delegate uint WaitCall(uint count, in nint handles, uint timeout, uint mask, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int PeekCall(out Message message, nint window, uint first, uint last, uint remove);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int TranslateCall(in Message message);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint DispatchCall(in Message message);
}
