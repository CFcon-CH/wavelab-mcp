using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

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
            RequireSuccess(invoke(proxy, IsReadyMember, Guid.Empty, 0, DispatchMethod, ref args, ref result, 0, 0));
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
}
