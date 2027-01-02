using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

// A raw IUnknown makes the exact QueryInterface response observable.
internal sealed class CallbackSink : IDisposable
{
    internal static readonly Guid UnknownId = new("00000000-0000-0000-C000-000000000046");
    private readonly GCHandle root;
    private readonly nint vtable;
    private readonly Delegate[] entries;
    private int references = 1;
    internal readonly ConcurrentQueue<(int Status, nuint Pid, int ApartmentResult, int Apartment)> Samples = new();
    public nint Pointer { get; }

    public CallbackSink()
    {
        entries = [new Query(QueryInterface), new Ref(AddRef), new Ref(Release)];
        root = GCHandle.Alloc(this);
        vtable = Marshal.AllocHGlobal(entries.Length * IntPtr.Size);
        for (int i = 0; i < entries.Length; i++)
            Marshal.WriteIntPtr(vtable, i * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(entries[i]));
        Pointer = Marshal.AllocHGlobal(IntPtr.Size);
        Marshal.WriteIntPtr(Pointer, vtable);
    }

    private int QueryInterface(nint self, in Guid iid, out nint result)
    {
        result = 0;
        if (iid == CallbackPoint.SinkId)
        {
            var attributes = new RpcAttributes { Version = 2, Flags = 0x10 }; // RPC_QUERY_CLIENT_PID
            int status = RpcServerInqCallAttributesW(0, ref attributes);
            int apartmentResult = CoGetApartmentType(out int apartment, out _);
            Samples.Enqueue((status, attributes.ClientPid, apartmentResult, apartment));
        }
        if (iid != UnknownId)
            return CallbackPoint.NoInterface;
        AddRef(self);
        result = self;
        return 0;
    }

    private uint AddRef(nint self) => (uint)Interlocked.Increment(ref references);

    private uint Release(nint self)
    {
        int count = Interlocked.Decrement(ref references);
        if (count == 0)
        {
            Marshal.FreeHGlobal(self);
            Marshal.FreeHGlobal(vtable);
            root.Free();
        }
        GC.KeepAlive(this);
        return (uint)count;
    }

    public void Dispose() => Release(Pointer);

    [StructLayout(LayoutKind.Sequential)]
    private struct RpcAttributes
    {
        public uint Version, Flags, ServerPrincipalNameLength;
        public nint ServerPrincipalName;
        public uint ClientPrincipalNameLength;
        public nint ClientPrincipalName;
        public uint AuthenticationLevel, AuthenticationService;
        public int NullSession, KernelModeCaller;
        public uint ProtocolSequence, IsClientLocal;
        public nuint ClientPid;
        public uint CallStatus, CallType;
        public nint CallLocalAddress;
        public ushort OpNum;
        public Guid InterfaceId;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Query(nint self, in Guid iid, out nint result);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint Ref(nint self);

    [DllImport("rpcrt4.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RpcServerInqCallAttributesW(nint binding, ref RpcAttributes attributes);
    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern int CoGetApartmentType(out int type, out int qualifier);
}
