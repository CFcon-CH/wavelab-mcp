using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Windows.ComHost;

// An IUnknown that always refuses IPropertyNotifySink. The RPC runtime may retain
// a reference after the STA deadline, so only the final Release frees its memory.
[SupportedOSPlatform("windows")]
internal sealed class CallbackPidSink : IDisposable
{
    internal static readonly Guid UnknownId = new("00000000-0000-0000-C000-000000000046");
    internal static readonly Guid PropertySinkId = new("9BFBBC02-EFF1-101A-84ED-00AA00341D07");
    internal const int NoInterface = unchecked((int)0x80004002);
    private static readonly Query QueryEntry = QueryInterface;
    private static readonly Ref AddEntry = AddRef;
    private static readonly Ref ReleaseEntry = Release;
    private static readonly nint Vtable = CreateVtable();
    private static readonly nint Rpc = NativeLibrary.Load("rpcrt4.dll", typeof(CallbackPidSink).Assembly, DllImportSearchPath.System32);
    private static readonly Inquiry ReadCaller = Marshal.GetDelegateForFunctionPointer<Inquiry>(
        NativeLibrary.GetExport(Rpc, "RpcServerInqCallAttributesW"));

    private readonly Lock gate = new();
    // The pinned cells hold the IUnknown vtable and a handle that roots this instance until final Release.
    private readonly nint[] instance = GC.AllocateArray<nint>(2, pinned: true);
    private readonly nuint expectedPid;
    private int references = 1;
    private bool active;
    private bool observed;
    private StartProofFailure? failure;
    internal nint Pointer => Marshal.UnsafeAddrOfPinnedArrayElement(instance, 0);

    internal CallbackPidSink(int expectedPid)
    {
        this.expectedPid = (nuint)expectedPid;
        instance[0] = Vtable;
        instance[1] = GCHandle.ToIntPtr(GCHandle.Alloc(this));
    }

    internal void Begin()
    {
        lock (gate)
            active = true;
    }

    internal bool End(out bool callbackObserved)
        => EndProof(out callbackObserved) is null;

    internal StartProofFailure? EndProof(out bool callbackObserved)
    {
        lock (gate)
        {
            active = false;
            callbackObserved = observed;
            return observed ? failure : new(StartProofStep.Callback, StartProofStatus.Unavailable);
        }
    }

    private void ObserveCaller()
    {
        lock (gate)
        {
            if (!active)
                return;
            var attributes = new RpcAttributes { Version = 2, Flags = 0x10 }; // RPC_QUERY_CLIENT_PID
            int status = ReadCaller(0, ref attributes);
            observed = true;
            var next = CheckCaller(expectedPid, status, attributes.ProtocolSequence, attributes.ClientPid);
            if (next?.Status == StartProofStatus.Conflict)
                failure = next;
            else
                failure ??= next;
        }
    }

    internal static bool Matches(nuint expected, int status, uint protocol, nuint actual) =>
        CheckCaller(expected, status, protocol, actual) is null;

    internal static StartProofFailure? CheckCaller(nuint expected, int status, uint protocol, nuint actual)
    {
        if (status != 0)
            return new(StartProofStep.Callback, StartProofStatus.Unavailable, unchecked((int)0x80070000) | (status & 0xffff));
        if (protocol != 3 || actual == 0) // ncalrpc, with a positive PID
            return new(StartProofStep.Callback, StartProofStatus.Unavailable);
        return actual == expected ? null : new(StartProofStep.Callback, StartProofStatus.Conflict);
    }

    private static nint CreateVtable()
    {
        nint table = RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(CallbackPidSink), 3 * IntPtr.Size);
        Marshal.WriteIntPtr(table, Marshal.GetFunctionPointerForDelegate(QueryEntry));
        Marshal.WriteIntPtr(table, IntPtr.Size, Marshal.GetFunctionPointerForDelegate(AddEntry));
        Marshal.WriteIntPtr(table, 2 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(ReleaseEntry));
        return table;
    }

    private static GCHandle Root(nint self) => GCHandle.FromIntPtr(Marshal.ReadIntPtr(self, IntPtr.Size));
    private static CallbackPidSink Instance(GCHandle root) => (CallbackPidSink)root.Target!;

    private static int QueryInterface(nint self, in Guid iid, out nint result)
    {
        result = 0;
        if (iid == PropertySinkId)
            Instance(Root(self)).ObserveCaller();
        if (iid != UnknownId)
            return NoInterface;
        AddRef(self);
        result = self;
        return 0;
    }

    private static uint AddRef(nint self) => (uint)Interlocked.Increment(ref Instance(Root(self)).references);

    private static uint Release(nint self)
    {
        var root = Root(self);
        int count = Interlocked.Decrement(ref Instance(root).references);
        if (count == 0)
            root.Free();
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
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Inquiry(nint binding, ref RpcAttributes attributes);
}
