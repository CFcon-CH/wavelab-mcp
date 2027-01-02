using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Windows.ComHost;

[SupportedOSPlatform("windows")]
internal static class DispatchNative
{
    private const uint LocalServer = 4;
    private const int IsReadyMember = 2;
    private const int InvokeSlot = 6;
    private const ushort DispatchMethod = 1;
    private const ushort VariantBool = 11;
    private const int StandardHeaderSize = 68; // OBJREF, STDOBJREF and DUALSTRINGARRAY header.
    private const uint MarshalContextLocal = 0;
    private const uint MarshalFlagsNormal = 0;
    private const int CannotConnect = unchecked((int)0x80040202);
    private static readonly Guid ContainerId = new("B196B284-BAB4-101A-B69C-00AA00341D07");
    private static readonly Guid GitClass = new("00000323-0000-0000-C000-000000000046");
    private static readonly Guid GitInterface = new("00000146-0000-0000-C000-000000000046");
    private static readonly Guid DispatchId = new("00020400-0000-0000-C000-000000000046");
    private static readonly nint Ole = NativeLibrary.Load("ole32.dll", typeof(DispatchNative).Assembly, DllImportSearchPath.System32);
    private static readonly nint Automation = NativeLibrary.Load("oleaut32.dll", typeof(DispatchNative).Assembly, DllImportSearchPath.System32);

    public static nint Activate(Guid classId)
    {
        RequireSuccess(Export<CreateInstance>(Ole, "CoCreateInstance")(classId, 0, LocalServer, DispatchId, out nint proxy));
        return proxy;
    }

    public static bool IsReady(nint proxy)
    {
        var args = new DISPPARAMS();
        var result = new NativeVariant { Type = 0, Boolean = 0 };
        var invoke = Marshal.GetDelegateForFunctionPointer<Invoke>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(proxy), InvokeSlot * IntPtr.Size));
        try
        {
            int hr = invoke(proxy, IsReadyMember, Guid.Empty, 0, DispatchMethod, ref args, ref result, 0, 0);
            // COM rejection of this synchronous read means readiness is still unobserved.
            if (hr is PlatformErrors.CallRejected or PlatformErrors.RetryLater)
                return false;
            RequireSuccess(hr);
            return DecodeBoolean(result.Type, result.Boolean);
        }
        finally
        {
            Export<ClearVariant>(Automation, "VariantClear")(ref result);
        }
    }

    internal static bool DecodeBoolean(ushort type, short value)
    {
        if (type != VariantBool || value is not (-1 or 0))
            throw new InvalidOperationException("IsReady did not return a VARIANT_BOOL.");
        return value == -1;
    }

    // Read only the standard OBJREF prefix of this exact interface; never unmarshal it.
    public static int? ProxyPid(nint proxy)
    {
        RequireSuccess(Export<CreateStream>(Ole, "CreateStreamOnHGlobal")(0, 1, out var stream));
        try
        {
            RequireSuccess(Export<MarshalInterface>(Ole, "CoMarshalInterface")(
                stream, DispatchId, proxy, MarshalContextLocal, 0, MarshalFlagsNormal));
            try
            {
                stream.Seek(0, 0, 0);
                byte[] header = new byte[StandardHeaderSize];
                nint count = Marshal.AllocCoTaskMem(sizeof(int));
                try
                {
                    stream.Read(header, header.Length, count);
                    return ParseProxyPid(header.AsSpan(0, Marshal.ReadInt32(count)));
                }
                finally
                {
                    Marshal.FreeCoTaskMem(count);
                }
            }
            finally
            {
                stream.Seek(0, 0, 0);
                RequireSuccess(Export<ReleaseData>(Ole, "CoReleaseMarshalData")(stream));
            }
        }
        finally
        {
            Marshal.ReleaseComObject(stream);
        }
    }

    internal static int? ParseProxyPid(ReadOnlySpan<byte> header)
    {
        if (header.Length < StandardHeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x574f454d
            || BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != 1 || new Guid(header.Slice(8, 16)) != DispatchId)
            return null;

        // Windows' use of IPID.Data2 as a 16-bit process number is undocumented behavior.
        // Any deviation rejects the evidence; the full PID and stable process identity must also match.
        return BinaryPrimitives.ReadUInt16LittleEndian(header[52..]);
    }

    // This identifies the caller, not the object behind proxy. A process running as
    // the same user could forward the sink to WaveLab and produce the expected PID.
    // This proof is weaker than the direct IPID match for PIDs up to 65535.
    internal static bool ProveCallbackPid(nint proxy, int expectedPid) => CheckCallbackPid(proxy, expectedPid) is null;

    internal static StartProofFailure? CheckCallbackPid(nint proxy, int expectedPid)
    {
        RequireSuccess(Marshal.QueryInterface(proxy, ContainerId, out nint container));
        try
        {
            RequireSuccess(Method<FindPoint>(container, 4)(container, CallbackPidSink.PropertySinkId, out nint point));
            try { return ProbePoint(point, expectedPid); }
            finally { Marshal.Release(point); }
        }
        finally { Marshal.Release(container); }
    }

    private static StartProofFailure? ProbePoint(nint point, int expectedPid)
    {
        var registered = new TaskCompletionSource<(CallbackPidSink Sink, uint Cookie)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Register the raw object on a COM-initialized MTA thread and keep it alive
        // throughout Advise, even if StaComHost has already returned a timeout.
        Task mta = Task.Run(() => HoldCallback(expectedPid, registered, finished.Task));
        try
        {
            // Setup can fail before the cookie is published. Observe that failure rather than waiting for a cookie forever.
            Task setup = Task.WhenAny(registered.Task, mta).GetAwaiter().GetResult();
            setup.GetAwaiter().GetResult();
            var (sink, cookie) = registered.Task.GetAwaiter().GetResult();
            nint git = OpenGit();
            try
            {
                RequireSuccess(Method<GetGlobal>(git, 5)(git, cookie, CallbackPidSink.UnknownId, out nint unknown));
                try { return Advise(point, sink, unknown); }
                finally { Marshal.Release(unknown); }
            }
            finally { Marshal.Release(git); }
        }
        finally
        {
            finished.SetResult();
            mta.GetAwaiter().GetResult();
        }
    }

    private static void HoldCallback(int pid, TaskCompletionSource<(CallbackPidSink, uint)> registered, Task finished)
    {
        Marshal.ThrowExceptionForHR(Export<Initialize>(Ole, "CoInitializeEx")(0, 0), new IntPtr(-1));
        try
        {
            using var sink = new CallbackPidSink(pid);
            nint git = OpenGit();
            try
            {
                RequireSuccess(Method<RegisterGlobal>(git, 3)(git, sink.Pointer, CallbackPidSink.UnknownId, out uint cookie));
                try
                {
                    registered.SetResult((sink, cookie));
                    finished.GetAwaiter().GetResult();
                }
                finally { RequireSuccess(Method<CookieCall>(git, 4)(git, cookie)); }
            }
            finally { Marshal.Release(git); }
        }
        finally { Export<Uninitialize>(Ole, "CoUninitialize")(); }
    }

    private static StartProofFailure? Advise(nint point, CallbackPidSink sink, nint unknown)
    {
        var advise = Method<Subscribe>(point, 5);
        sink.Begin();
        int result;
        uint cookie;
        bool observed;
        StartProofFailure? failure;
        try { result = advise(point, unknown, out cookie); }
        finally { failure = sink.EndProof(out observed); }
        if (ProcessEvidence.IsBusy(result) && !observed)
            throw new COMException("Advise was rejected before a callback was observed.", result);
        if (result >= 0)
            _ = Method<CookieCall>(point, 6)(point, cookie);
        if (result == CannotConnect)
            return failure;
        if (failure?.Status == StartProofStatus.Conflict)
            return failure with { HResult = result };
        return new(StartProofStep.Callback, StartProofStatus.Unavailable, failure?.HResult ?? result);
    }

    private static nint OpenGit()
    {
        RequireSuccess(Export<CreateInstance>(Ole, "CoCreateInstance")(GitClass, 0, 1, GitInterface, out nint git));
        return git;
    }

    private static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    private static T Export<T>(nint library, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

    private static void RequireSuccess(int result)
    {
        if (result != 0)
            throw new COMException("COM did not return S_OK.", result);
    }

    // The Windows x64 VARIANT union can hold a pair of pointers. Leave room for the full native result.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct NativeVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public short Boolean;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CreateInstance(in Guid id, nint outer, uint context, in Guid iid, out nint proxy);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Invoke(nint self, int member, in Guid iid, uint locale, ushort flags, ref DISPPARAMS args,
        ref NativeVariant result, nint exception, nint errorIndex);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int ClearVariant(ref NativeVariant value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CreateStream(nint memory, int deleteOnRelease, [MarshalAs(UnmanagedType.Interface)] out IStream stream);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int MarshalInterface(IStream stream, in Guid iid, nint proxy, uint context, nint reserved, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int ReleaseData(IStream stream);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Initialize(nint reserved, uint apartment);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Uninitialize();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int FindPoint(nint self, in Guid iid, out nint point);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int RegisterGlobal(nint self, nint instance, in Guid iid, out uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int GetGlobal(nint self, uint cookie, in Guid iid, out nint instance);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Subscribe(nint self, nint unknown, out uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CookieCall(nint self, uint cookie);
}
