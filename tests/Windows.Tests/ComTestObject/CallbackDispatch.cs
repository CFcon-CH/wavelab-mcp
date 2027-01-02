using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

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
            return unchecked((int)0x80040200);
        point = Marshal.GetComInterfaceForObject(new CallbackPoint(), typeof(ICallbackPoint));
        return 0;
    }
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class CallbackPoint : ICallbackPoint
{
    internal static readonly Guid SinkId = new("9BFBBC02-EFF1-101A-84ED-00AA00341D07");
    internal const int CannotConnect = unchecked((int)0x80040202);
    internal const int NoInterface = unchecked((int)0x80004002);

    public int GetConnectionInterface(out Guid iid) { iid = SinkId; return 0; }
    public int GetConnectionPointContainer(out nint container) => NotImplemented(out container);
    public int EnumConnections(out nint connections) => NotImplemented(out connections);
    public int Unadvise(uint cookie) => unchecked((int)0x80040200);

    public int Advise(nint unknown, out uint cookie)
    {
        cookie = 0;
        int query = Marshal.QueryInterface(unknown, SinkId, out nint sink);
        Console.WriteLine($"server-pid={Environment.ProcessId} qi=0x{query:X8}");
        Console.Out.Flush();
        if (query == NoInterface)
            return CannotConnect;
        if (query >= 0)
            Marshal.Release(sink);
        return unchecked((int)0x8000FFFF);
    }

    internal static int NotImplemented(out nint value)
    {
        value = 0;
        return unchecked((int)0x80004001);
    }
}
