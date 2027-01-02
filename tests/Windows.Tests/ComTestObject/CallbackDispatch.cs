using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

// Implement the system interfaces and their existing proxy/stub, without a typelib or registration changes.
[ComVisible(true)]
[Guid("B196B284-BAB4-101A-B69C-00AA00341D07")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ICallbackContainer
{
    [PreserveSig] int EnumConnectionPoints(out nint points);
    [PreserveSig] int FindConnectionPoint(in Guid iid, out nint point);
}

[ComVisible(true)]
[Guid("B196B286-BAB4-101A-B69C-00AA00341D07")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ICallbackPoint
{
    [PreserveSig] int GetConnectionInterface(out Guid iid);
    [PreserveSig] int GetConnectionPointContainer(out nint container);
    [PreserveSig] int Advise(nint unknown, out uint cookie);
    [PreserveSig] int Unadvise(uint cookie);
    [PreserveSig] int EnumConnections(out nint connections);
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IProbeDispatch))]
public sealed class CallbackDispatch : IProbeDispatch, ICallbackContainer
{
    public void Ping() { }
    public bool IsReady() => true;
    public int EnumConnectionPoints(out nint points) => CallbackPoint.NotImplemented(out points);

    public int FindConnectionPoint(in Guid iid, out nint point)
    {
        point = 0;
        if (iid != CallbackPoint.SinkId)
            return unchecked((int)0x80040200); // CONNECT_E_NOCONNECTION
        point = Marshal.GetComInterfaceForObject(new CallbackPoint(), typeof(ICallbackPoint));
        return 0;
    }
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class CallbackPoint : ICallbackPoint
{
    internal static readonly Guid SinkId = new("9BFBBC02-EFF1-101A-84ED-00AA00341D07");
    private nint subscribed;
    private uint nextCookie;

    public int GetConnectionInterface(out Guid iid) { iid = SinkId; return 0; }
    public int GetConnectionPointContainer(out nint container) => NotImplemented(out container);
    public int EnumConnections(out nint connections) => NotImplemented(out connections);

    public int Advise(nint unknown, out uint cookie)
    {
        cookie = 0;
        if (subscribed != 0 || unknown == 0)
            return unchecked((int)0x80070057);
        uint attempt = ++nextCookie;
        // First subscription follows Qt: QI only. The second is a separate method control.
        int query = Marshal.QueryInterface(unknown, SinkId, out nint sink);
        Console.WriteLine($"server-pid={Environment.ProcessId} advise={attempt} qi=0x{query:X8}");
        if (query < 0)
            return query;
        try
        {
            if (attempt == 2)
            {
                int changed = CallbackAbi.Method<CallbackAbi.Changed>(sink, 3)(sink, 11);
                Console.WriteLine($"server-pid={Environment.ProcessId} on-changed=0x{changed:X8}");
                if (changed < 0)
                    return changed;
            }
            Marshal.AddRef(unknown);
            subscribed = unknown;
            cookie = attempt;
            return 0;
        }
        finally
        {
            Marshal.Release(sink);
        }
    }

    public int Unadvise(uint cookie)
    {
        if (subscribed == 0 || cookie != nextCookie)
            return unchecked((int)0x80040200);
        nint old = subscribed;
        subscribed = 0;
        Marshal.Release(old);
        Console.WriteLine($"server-pid={Environment.ProcessId} unadvise={cookie}");
        return 0;
    }

    internal static int NotImplemented(out nint value)
    {
        value = 0;
        return unchecked((int)0x80004001);
    }
}

internal static class CallbackAbi
{
    public static T Method<T>(nint self, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size));

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int Changed(nint self, int dispid);
}
