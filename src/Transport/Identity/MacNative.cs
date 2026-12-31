using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WaveLab.Mcp.Transport.Identity;

[SupportedOSPlatform("macos")]
internal static class MacNative
{
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
    private const uint NoFollowAny = 0x800;
    private const uint NoFollow = 1;
    private const int LocalPeerToken = 6;
    internal const uint DirectoryNode = 2;
    internal const uint SocketNode = 6;

    internal static uint EffectiveUid() => geteuid();

    internal static string AccountHome(uint uid)
    {
        var buffer = GCHandle.Alloc(new byte[16384], GCHandleType.Pinned);
        try
        {
            if (getpwuid_r(uid, out Passwd user, buffer.AddrOfPinnedObject(), 16384, out IntPtr result) != 0 || result == IntPtr.Zero)
                throw new UnauthorizedAccessException("No local account directory.");
            return Marshal.PtrToStringUTF8(user.Home) ?? throw new UnauthorizedAccessException("No local account directory.");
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
        if (getaudit_addr(out AuditInfo audit, Marshal.SizeOf<AuditInfo>()) != 0)
            throw new UnauthorizedAccessException("No local audit session.");
        return audit.Session;
    }

    internal static (uint Uid, uint Session, byte[] Token) ReadPeer(Socket socket)
    {
        if (getpeereid(socket.SafeHandle, out uint uid, out _) != 0)
            throw new UnauthorizedAccessException("Missing local peer credentials.");
        byte[] raw = new byte[32];
        if (socket.GetRawSocketOption(0, LocalPeerToken, raw) != raw.Length)
            throw new UnauthorizedAccessException("Missing local peer audit token.");
        uint session = audit_token_to_asid(MemoryMarshal.Read<AuditToken>(raw));
        return (uid, session, raw);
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

    [DllImport(SystemLibrary)]
    private static extern uint geteuid();

    [DllImport(SystemLibrary)]
    private static extern int getpwuid_r(uint uid, out Passwd user, IntPtr buffer, nuint length, out IntPtr result);

    [DllImport(SystemLibrary, SetLastError = true)]
    private static extern int getattrlist([MarshalAs(UnmanagedType.LPUTF8Str)] string path, ref AttrList list, out Node output,
        nuint length, nuint options);

    [DllImport(SystemLibrary)]
    private static extern int getpeereid(SafeSocketHandle socket, out uint uid, out uint gid);

    [DllImport(SystemLibrary)]
    private static extern int getaudit_addr(out AuditInfo audit, int length);

    [DllImport("/usr/lib/libbsm.0.dylib")]
    private static extern uint audit_token_to_asid(AuditToken token);
}
