using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.Windows.CarrierOps;

/// <summary>The system calls for one name inside an open folder. A link is opened itself, never its target.</summary>
[SupportedOSPlatform("windows")]
internal static class FolderEntry
{
    public const uint ReadData = 0x1;
    public const uint WriteData = 0x2;
    public const uint Traverse = 0x20;
    public const uint DeleteEntry = 0x10000;
    public const uint OpenExisting = 1;
    public const uint CreateNew = 2;
    public const uint OpenOrCreate = 3;
    public const int NameMissing = unchecked((int)0xC0000034);
    public const int NameTaken = unchecked((int)0xC0000035);

    private const uint ReadAttributes = 0x80;
    private const uint Synchronize = 0x100000;
    private const uint IgnoreCase = 0x40;
    private const uint IsFolder = 0x1;

    // Synchronous, and a link itself instead of its target.
    private const uint AlwaysSet = 0x20 | 0x200000;
    private const int IdInfo = 18;
    private const int DispositionInfo = 21;

    // The name is free at once, even if a virus scanner still reads the file. File.Delete does the same.
    private static readonly byte[] DeleteNow = [0x1 | 0x2, 0, 0, 0];

    /// <summary>Opens or creates one name inside an open folder and returns it open in one step.</summary>
    /// <param name="parent">Null only for a drive.</param>
    /// <param name="share">
    /// Null for a folder. It cannot be renamed or deleted while it is open. For a file, a folder with this name is opened as well.
    /// </param>
    /// <returns>The status of the system, 0 if it is open.</returns>
    public static int Open(SafeFileHandle? parent, string name, uint access, uint disposition, FileShare? share, byte[]? security,
        out SafeFileHandle entry)
    {
        uint options = share is null ? AlwaysSet | IsFolder : AlwaysSet;
        ushort bytes = checked((ushort)(name.Length * sizeof(char)));
        var text = GCHandle.Alloc(name, GCHandleType.Pinned);
        var rights = GCHandle.Alloc(security, GCHandleType.Pinned);
        var counted = GCHandle.Alloc(new NativeName { Used = bytes, Size = bytes, Start = text.AddrOfPinnedObject() }, GCHandleType.Pinned);
        var lease = new SafeHandleMarshaller<SafeFileHandle>.ManagedToUnmanagedIn();
        try
        {
            var place = new NativePlace
            {
                Size = Marshal.SizeOf<NativePlace>(), FullName = counted.AddrOfPinnedObject(), Flags = IgnoreCase,
                Rights = rights.AddrOfPinnedObject(),
            };
            if (parent is not null)
            {
                lease.FromManaged(parent);
                place.Parent = lease.ToUnmanaged();
            }
            return Exports.NtCreateFile(out entry, access | ReadAttributes | Synchronize, ref place, out _, 0, 0,
                (uint)(share ?? FileShare.ReadWrite), disposition, options, 0, 0);
        }
        finally
        {
            lease.Free();
            counted.Free();
            rights.Free();
            text.Free();
        }
    }

    public static SafeFileHandle Require(int status, SafeFileHandle entry) =>
        status == 0 ? entry : throw new IOException($"Windows refused the entry (0x{status:X8}).");

    public static bool Delete(SafeFileHandle entry) => Exports.SetFileInformation(entry, DispositionInfo, DeleteNow, (uint)DeleteNow.Length);

    public static bool IsLink(SafeFileHandle entry) => File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint);

    /// <summary>False for a link and a folder.</summary>
    public static bool IsPlainFile(SafeFileHandle entry) =>
        (File.GetAttributes(entry) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0;

    /// <summary>Volume and file number. A new folder gets another one, even with the same name.</summary>
    public static string Identify(SafeFileHandle entry) => Convert.ToHexString(WindowsFiles.Query(entry, IdInfo, 24));

    // Generated interop code would need unsafe blocks in the project. The system modules stay loaded.
    private static class Exports
    {
        internal static readonly NtCreateFileCall NtCreateFile = Bind<NtCreateFileCall>("ntdll.dll", "NtCreateFile");
        internal static readonly SetFileInformationCall SetFileInformation = Bind<SetFileInformationCall>("kernel32.dll", "SetFileInformationByHandle");

        private static T Bind<T>(string library, string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(
            NativeLibrary.GetExport(NativeLibrary.Load(library, typeof(FolderEntry).Assembly, DllImportSearchPath.System32), name));
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int NtCreateFileCall(out SafeFileHandle entry, uint access, ref NativePlace place, out NativeResult result,
        nint size, uint attributes, uint share, uint disposition, uint options, nint extra, uint extraLength);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool SetFileInformationCall(SafeFileHandle entry, int kind, byte[] value, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeName
    {
        public ushort Used;
        public ushort Size;
        public nint Start;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePlace
    {
        public int Size;
        public nint Parent;
        public nint FullName;
        public uint Flags;
        public nint Rights;
        public nint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeResult
    {
        public nint Status;
        public nint Information;
    }
}
