using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

// Raw COM sink: a CCW could satisfy QueryInterface without calling managed test code.
internal sealed class CallbackSink : IDisposable
{
    private static readonly Guid UnknownId = new("00000000-0000-0000-C000-000000000046");
    private readonly GCHandle root;
    private readonly nint vtable;
    private readonly Delegate[] entries;
    private int references = 1;
    private readonly string phase;
    private readonly ConcurrentQueue<string> samples;
    public nint Pointer { get; }

    public CallbackSink(string phase, ConcurrentQueue<string> samples)
    {
        this.phase = phase;
        this.samples = samples;
        entries = [new Query(QueryInterface), new Ref(AddRef), new Ref(Release),
            new CallbackAbi.Changed((_, id) => Note($"OnChanged({id})")),
            new CallbackAbi.Changed((_, id) => Note($"OnRequestEdit({id})"))];
        root = GCHandle.Alloc(this);
        vtable = Marshal.AllocHGlobal(entries.Length * IntPtr.Size);
        for (int i = 0; i < entries.Length; i++)
            Marshal.WriteIntPtr(vtable, i * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(entries[i]));
        Pointer = Marshal.AllocHGlobal(IntPtr.Size);
        Marshal.WriteIntPtr(Pointer, vtable);
    }

    private int QueryInterface(nint self, in Guid iid, out nint result)
    {
        Note($"QI({iid:D})");
        result = 0;
        if (iid != UnknownId && iid != CallbackPoint.SinkId)
            return unchecked((int)0x80004002); // E_NOINTERFACE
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

    private int Note(string name)
    {
        Record(samples, phase, name);
        return 0;
    }

    internal static void Record(ConcurrentQueue<string> samples, string phase, string name)
    {
        var attributes = new RpcAttributes { Version = 2, Flags = 0x10 }; // RPC_QUERY_CLIENT_PID
        int status = RpcServerInqCallAttributesW(0, ref attributes);
        int apartment = CoGetApartmentType(out int type, out int qualifier);
        string caller = "-";
        if (status == 0 && attributes.ClientPid is > 0 and <= int.MaxValue)
        {
            try
            {
                using var process = Process.GetProcessById((int)attributes.ClientPid);
                caller = process.ProcessName;
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                caller = "unavailable";
            }
        }
        samples.Enqueue($"phase={phase} event={name} rpc-status={status} client-pid={attributes.ClientPid} " +
            $"caller={caller} protseq={attributes.ProtocolSequence} opnum={attributes.OpNum} iid={attributes.InterfaceId:D} " +
            $"thread={GetCurrentThreadId()} apartment-hr=0x{apartment:X8} type={type} qualifier={qualifier}");
    }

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
    private static extern int CoGetApartmentType(out int type, out int qualifier);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetCurrentThreadId();
}
