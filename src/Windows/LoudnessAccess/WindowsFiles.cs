using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.Windows.LoudnessAccess;

/// <summary>What Windows reports about an open file or folder itself, never about the target of a link.</summary>
/// <param name="Links">The number of names the file has.</param>
/// <param name="Identity">The volume and the number of the file on it. Renaming keeps it, a new file gets another one.</param>
internal readonly record struct FileFacts(uint Attributes, uint ReparseTag, uint Links, string Identity);

/// <summary>
/// The few system calls behind the file access. Only tests replace one of them, to change something between two calls or to play
/// a system that a test machine does not have.
/// </summary>
[SupportedOSPlatform("windows")]
internal class WindowsFiles
{
    private const uint ReadData = 0x1;
    private const uint Traverse = 0x20;
    private const uint ReadAttributes = 0x80;
    private const uint Synchronize = 0x100000;
    private const uint ShareRead = 0x1;
    private const uint ShareWrite = 0x2;
    private const uint IsFolder = 0x1;
    private const uint IgnoreCase = 0x40;

    // No folder, and no fetching of content that is stored elsewhere. Windows refuses the second one for folders.
    private const uint IsFile = 0x40 | 0x400000;

    // Synchronous, and the link itself instead of its target.
    private const uint AlwaysSet = 0x20 | 0x200000;
    private const int StandardInfo = 1;
    private const int AttributeTagInfo = 9;
    private const int IdInfo = 18;

    /// <summary>What a drive letter stands for right now. Empty if it stands for nothing.</summary>
    public virtual string ReadDriveTarget(string drive)
    {
        char[] buffer = new char[1024];
        uint length = Exports.QueryDosDevice(drive, buffer, (uint)buffer.Length);
        return new string(buffer, 0, (int)length).Split('\0')[0];
    }

    /// <summary>
    /// Opens one name relative to an open folder. While it is open, a folder cannot be renamed or deleted and a file cannot be
    /// changed either. Fails if somebody has the file open for writing.
    /// </summary>
    /// <param name="parent">Null only for the root of a volume.</param>
    /// <returns>The status of the system, 0 if it is open.</returns>
    public virtual int Open(SafeFileHandle? parent, string name, bool isFolder, out SafeFileHandle handle)
    {
        uint access = ReadAttributes | Synchronize | (isFolder ? Traverse : ReadData);
        uint share = isFolder ? ShareRead | ShareWrite : ShareRead;
        uint options = AlwaysSet | (isFolder ? IsFolder : IsFile);
        var root = new SafeHandleMarshaller<SafeFileHandle>.ManagedToUnmanagedIn();
        nint text = Marshal.StringToHGlobalUni(name);
        nint counted = Marshal.AllocHGlobal(Marshal.SizeOf<CountedText>());
        try
        {
            ushort bytes = checked((ushort)(name.Length * sizeof(char)));
            Marshal.StructureToPtr(new CountedText { Length = bytes, Capacity = bytes, Text = text }, counted, fDeleteOld: false);
            var target = new ObjectAttributes { Length = Marshal.SizeOf<ObjectAttributes>(), Name = counted, Attributes = IgnoreCase };
            if (parent is not null)
            {
                root.FromManaged(parent);
                target.Root = root.ToUnmanaged();
            }
            return Exports.NtOpenFile(out handle, access, ref target, out _, share, options);
        }
        finally
        {
            root.Free();
            Marshal.FreeHGlobal(counted);
            Marshal.FreeHGlobal(text);
        }
    }

    /// <exception cref="IOException">Windows does not tell, or the file system has no such numbers.</exception>
    public virtual FileFacts Inspect(SafeFileHandle handle)
    {
        byte[] tag = Query(handle, AttributeTagInfo, 8);
        byte[] standard = Query(handle, StandardInfo, 24);
        return new FileFacts(BinaryPrimitives.ReadUInt32LittleEndian(tag), BinaryPrimitives.ReadUInt32LittleEndian(tag.AsSpan(4)),
            BinaryPrimitives.ReadUInt32LittleEndian(standard.AsSpan(16)), Convert.ToHexString(Query(handle, IdInfo, 24)));
    }

    internal static byte[] Query(SafeFileHandle handle, int kind, int size)
    {
        byte[] buffer = new byte[size];
        if (!Exports.GetFileInformation(handle, kind, buffer, (uint)size))
            throw new IOException("Windows does not describe the open file.");
        return buffer;
    }

    // Generated interop code would need unsafe blocks in the project. The system modules stay loaded.
    private static class Exports
    {
        internal static readonly NtOpenFileCall NtOpenFile = Bind<NtOpenFileCall>("ntdll.dll", "NtOpenFile");
        internal static readonly GetFileInformationCall GetFileInformation = Bind<GetFileInformationCall>("kernel32.dll", "GetFileInformationByHandleEx");
        internal static readonly QueryDosDeviceCall QueryDosDevice = Bind<QueryDosDeviceCall>("kernel32.dll", "QueryDosDeviceW");

        private static T Bind<T>(string library, string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(
            NativeLibrary.GetExport(NativeLibrary.Load(library, typeof(WindowsFiles).Assembly, DllImportSearchPath.System32), name));
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int NtOpenFileCall(out SafeFileHandle handle, uint access, ref ObjectAttributes target, out StatusBlock result,
        uint share, uint options);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool GetFileInformationCall(SafeFileHandle handle, int kind, [Out] byte[] buffer, uint size);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate uint QueryDosDeviceCall(string drive, [Out] char[] buffer, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct CountedText
    {
        public ushort Length;
        public ushort Capacity;
        public nint Text;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public nint Root;
        public nint Name;
        public uint Attributes;
        public nint SecurityDescriptor;
        public nint QualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StatusBlock
    {
        public nint Status;
        public nint Information;
    }
}
