using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.Windows.CarrierOps;

/// <summary>
/// Creates a folder exclusively and deletes only that one. The usual calls accept an existing folder, follow links in the path and
/// delete whatever has the name by then. Here every name is opened inside the folder that was checked just before, so a path that
/// changes meanwhile leads nowhere else.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PrivateFolder
{
    private const uint ListFolder = 0x1;
    private const uint Traverse = 0x20;
    private const uint ReadAttributes = 0x80;
    private const uint DeleteEntry = 0x10000;
    private const uint Synchronize = 0x100000;
    private const uint ShareReadWrite = 0x1 | 0x2;
    private const uint ShareDelete = 0x4;
    private const uint OpenExisting = 1;
    private const uint CreateNew = 2;
    private const uint OpenOrCreate = 3;
    private const uint IgnoreCase = 0x40;
    private const uint IsFolder = 0x1;
    private const uint IsFile = 0x40;

    // Synchronous, and a link itself instead of its target.
    private const uint AlwaysSet = 0x20 | 0x200000;
    private const int NameTaken = unchecked((int)0xC0000035);
    private const int IdInfo = 18;
    private const int DispositionInfo = 21;

    // The name is free at once, even if a virus scanner still reads the file. File.Delete does the same.
    private static readonly byte[] DeleteNow = [0x1 | 0x2, 0, 0, 0];

    /// <summary>
    /// Creates a folder and its missing parents for the current user and the system only, without inherited rights. Existing
    /// parents stay as they are.
    /// </summary>
    /// <param name="path">A full path on a drive.</param>
    /// <returns>
    /// The identity of the new folder. Null if the name is taken or a parent is a link. Then nothing was changed there.
    /// </returns>
    public static string? Create(string path)
    {
        using var user = WindowsIdentity.GetCurrent();
        var access = new DirectorySecurity();
        access.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        access.AddAccessRule(FullAccess(user.User!));
        access.AddAccessRule(FullAccess(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)));
        byte[] rights = access.GetSecurityDescriptorBinaryForm();
        using var parent = OpenParent(path, OpenOrCreate, rights);
        if (parent is null)
            return null;
        int status = Open(parent, Path.GetFileName(path), ReadAttributes | Synchronize, CreateNew, IsFolder, rights, out var folder);
        using (folder)
            return status == NameTaken ? null : Identify(Require(status, folder));
    }

    /// <summary>
    /// Deletes the own files in the folder and then the folder, if the path still leads to the folder with this identity and no
    /// parent is a link. Links and folders inside stay, as does a file that is in use.
    /// </summary>
    /// <param name="isOwn">Decides by the name of a file. Not asked if another folder is there.</param>
    /// <returns>False if another folder is there, then nothing was changed, or if something is left in the folder.</returns>
    public static bool Remove(string path, string identity, Func<string, bool> isOwn)
    {
        using var parent = OpenParent(path, OpenExisting, null);
        if (parent is null)
            return false;
        using var folder = OpenFolder(parent, Path.GetFileName(path), ListFolder | DeleteEntry, OpenExisting, null);
        if (Identify(folder) != identity)
            return false;
        // The path only supplies names. What is deleted is looked up in the open folder.
        foreach (string name in Directory.GetFiles(path).Select(file => Path.GetFileName(file)).Where(isOwn))
            DeleteFile(folder, name);
        return Delete(folder);
    }

    /// <summary>Goes from the drive to the parent, one name at a time.</summary>
    /// <returns>Null if one of them is a link.</returns>
    private static SafeFileHandle? OpenParent(string path, uint disposition, byte[]? rights)
    {
        string drive = Path.GetPathRoot(path)!;
        var current = OpenFolder(null, @"\??\" + drive, Traverse, OpenExisting, null);
        foreach (string name in path[drive.Length..].Split(Path.DirectorySeparatorChar)[..^1])
        {
            using var parent = current;
            current = OpenFolder(parent, name, Traverse, disposition, rights);
            if (!IsLink(current))
                continue;
            current.Dispose();
            return null;
        }
        return current;
    }

    private static SafeFileHandle OpenFolder(SafeFileHandle? parent, string name, uint access, uint disposition, byte[]? rights) =>
        Require(Open(parent, name, access | ReadAttributes | Synchronize, disposition, IsFolder, rights, out var folder), folder);

    private static void DeleteFile(SafeFileHandle folder, string name)
    {
        int status = Open(folder, name, DeleteEntry | ReadAttributes | Synchronize, OpenExisting, IsFile, null, out var file);
        using (file)
        {
            if (status == 0 && !IsLink(file))
                Delete(file);
        }
    }

    private static bool Delete(SafeFileHandle entry) => Exports.SetFileInformation(entry, DispositionInfo, DeleteNow, (uint)DeleteNow.Length);

    private static bool IsLink(SafeFileHandle entry) => File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint);

    private static FileSystemAccessRule FullAccess(SecurityIdentifier account) => new(account, FileSystemRights.FullControl,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);

    /// <summary>Volume and file number. A new folder gets another one, even with the same name.</summary>
    private static string Identify(SafeFileHandle folder) => Convert.ToHexString(WindowsFiles.Query(folder, IdInfo, 24));

    private static SafeFileHandle Require(int status, SafeFileHandle folder) =>
        status == 0 ? folder : throw new IOException($"Windows refused the folder (0x{status:X8}).");

    /// <summary>The system call that opens or creates one name inside an open folder and returns it open in one step.</summary>
    /// <param name="parent">Null only for a drive.</param>
    private static int Open(SafeFileHandle? parent, string name, uint access, uint disposition, uint kind, byte[]? security,
        out SafeFileHandle entry)
    {
        uint share = kind == IsFolder ? ShareReadWrite : ShareReadWrite | ShareDelete;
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
            return Exports.NtCreateFile(out entry, access, ref place, out _, 0, 0, share, disposition, AlwaysSet | kind, 0, 0);
        }
        finally
        {
            lease.Free();
            counted.Free();
            rights.Free();
            text.Free();
        }
    }

    // Generated interop code would need unsafe blocks in the project. The system modules stay loaded.
    private static class Exports
    {
        internal static readonly NtCreateFileCall NtCreateFile = Bind<NtCreateFileCall>("ntdll.dll", "NtCreateFile");
        internal static readonly SetFileInformationCall SetFileInformation = Bind<SetFileInformationCall>("kernel32.dll", "SetFileInformationByHandle");

        private static T Bind<T>(string library, string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(
            NativeLibrary.GetExport(NativeLibrary.Load(library, typeof(PrivateFolder).Assembly, DllImportSearchPath.System32), name));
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
