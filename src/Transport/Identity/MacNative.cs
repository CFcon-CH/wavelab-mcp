using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WaveLab.Mcp.Transport.Identity;

[SupportedOSPlatform("macos")]
internal static class MacNative
{
    private const uint NoFollowAny = 0x800;
    private const uint NoFollow = 1;
    private const int LocalPeerToken = 6;
    internal const uint DirectoryNode = 2;
    internal const uint SocketNode = 6;
    // Keep both system modules loaded for the lifetime of the delegates.
    private static readonly IntPtr SystemLibrary = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
    private static readonly IntPtr AuditLibrary = NativeLibrary.Load("/usr/lib/libbsm.0.dylib");
    private static readonly GeteuidCall geteuid = Bind<GeteuidCall>(SystemLibrary, "geteuid");
    private static readonly GetpwuidRCall getpwuid_r = Bind<GetpwuidRCall>(SystemLibrary, "getpwuid_r");
    private static readonly GetattrlistCall getattrlist = Bind<GetattrlistCall>(SystemLibrary, "getattrlist");
    private static readonly GetpeereidCall getpeereid = Bind<GetpeereidCall>(SystemLibrary, "getpeereid");
    private static readonly GetauditAddrCall getaudit_addr = Bind<GetauditAddrCall>(SystemLibrary, "getaudit_addr");
    private static readonly AuditTokenToAsidCall audit_token_to_asid = Bind<AuditTokenToAsidCall>(AuditLibrary, "audit_token_to_asid");

    internal static uint EffectiveUid() => geteuid();

    internal static string AccountHome(uint uid)
    {
        var buffer = GCHandle.Alloc(new byte[16384], GCHandleType.Pinned);
        try
        {
            int status = getpwuid_r(uid, out Passwd user, buffer.AddrOfPinnedObject(), 16384, out IntPtr result);
            Require(status == 0);
            Require(result != IntPtr.Zero);
            Require(user.Home != IntPtr.Zero);
            return Marshal.PtrToStringUTF8(user.Home)!;
        }
        finally
        {
            buffer.Free();
        }
    }

    internal static Node? ReadNode(string path)
    {
        var request = new AttrList { Count = 5, Common = 0x00028008 };
        if (getattrlist(path, ref request, out Node node, (nuint)Marshal.SizeOf<Node>(), (nuint)(NoFollowAny | NoFollow)) == 0)
            return node;
        int error = Marshal.GetLastPInvokeError();
        if (error == 2)
            return null;
        throw new UnauthorizedAccessException("Local identity path cannot be verified.");
    }

    internal static uint CurrentSession()
    {
        Require(getaudit_addr(out AuditInfo audit, Marshal.SizeOf<AuditInfo>()) == 0);
        return audit.Session;
    }

    internal static (uint Uid, uint Session, byte[] Token) ReadPeer(Socket socket)
    {
        Require(getpeereid(socket.SafeHandle, out uint uid, out _) == 0);
        byte[] raw = new byte[32];
        Require(socket.GetRawSocketOption(0, LocalPeerToken, raw) == raw.Length);
        uint session = audit_token_to_asid(MemoryMarshal.Read<AuditToken>(raw));
        return (uid, session, raw);
    }

    private static T Bind<T>(IntPtr library, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

    private static void Require(bool found)
    {
        if (!found)
            throw new UnauthorizedAccessException("Darwin local identity cannot be verified.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Passwd
    {
        public IntPtr Name;
        public IntPtr Password;
        public uint Uid;
        public uint Gid;
        public long Change;
        public IntPtr Class;
        public IntPtr Gecos;
        public IntPtr Home;
        public IntPtr Shell;
        public long Expire;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttrList
    {
        public ushort Count;
        public ushort Reserved;
        public uint Common;
        public uint Volume;
        public uint Directory;
        public uint File;
        public uint Fork;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Node
    {
        public uint Length;
        public uint Kind;
        public uint Owner;
        public uint Mode;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct AuditInfo
    {
        [FieldOffset(36)] public uint Session;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct AuditToken
    {
        [FieldOffset(0)] public ulong Word0;
        [FieldOffset(8)] public ulong Word1;
        [FieldOffset(16)] public ulong Word2;
        [FieldOffset(24)] public ulong Word3;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GeteuidCall();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetpwuidRCall(uint uid, out Passwd user, IntPtr buffer, nuint length, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, SetLastError = true)]
    private delegate int GetattrlistCall([MarshalAs(UnmanagedType.LPUTF8Str)] string path, ref AttrList list, out Node output,
        nuint length, nuint options);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetpeereidCall(SafeSocketHandle socket, out uint uid, out uint gid);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetauditAddrCall(out AuditInfo audit, int length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint AuditTokenToAsidCall(AuditToken token);
}
