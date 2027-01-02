using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.Windows.CarrierOps;

/// <summary>
/// Creates a folder exclusively and deletes only that one. The usual calls accept an existing folder and delete whatever has the
/// name by then.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PrivateFolder
{
    private const uint ListFolder = 0x1;
    private const uint ReadAttributes = 0x80;
    private const uint DeleteFolder = 0x10000;
    private const uint Synchronize = 0x100000;
    private const uint ShareReadWrite = 0x1 | 0x2;
    private const uint OpenExisting = 1;
    private const uint CreateNew = 2;

    // A folder, synchronous, and a link itself instead of its target.
    private const uint Options = 0x1 | 0x20 | 0x200000;
    private const int NameTaken = unchecked((int)0xC0000035);
    private const int DispositionInfo = 4;
    private const int IdInfo = 18;

    /// <summary>
    /// Creates a folder and its missing parents for the current user and the system only, without inherited rights. Existing
    /// parents stay as they are.
    /// </summary>
    /// <returns>The identity of the new folder. Null if the name is taken, then nothing was changed.</returns>
    public static string? Create(string path)
    {
        using var user = WindowsIdentity.GetCurrent();
        var access = new DirectorySecurity();
        access.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        access.AddAccessRule(FullAccess(user.User!));
        access.AddAccessRule(FullAccess(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)));
        access.CreateDirectory(Path.GetDirectoryName(path)!);
        int status = Open(path, ReadAttributes | Synchronize, CreateNew, access.GetSecurityDescriptorBinaryForm(), out var folder);
        using (folder)
            return status == NameTaken ? null : Identify(status, folder);
    }

    /// <summary>
    /// Runs the action and deletes the folder, if the path still leads to the folder with this identity. The folder is open
    /// meanwhile, so nobody can rename or replace it.
    /// </summary>
    /// <returns>False if another folder is there, then the action does not run, or if something is left in the folder.</returns>
    public static bool Remove(string path, string identity, Action removeContent)
    {
        int status = Open(path, ListFolder | ReadAttributes | DeleteFolder | Synchronize, OpenExisting, null, out var folder);
        using (folder)
        {
            if (Identify(status, folder) != identity)
                return false;
            removeContent();
            return Exports.SetFileInformation(folder, DispositionInfo, [1], 1);
        }
    }

    private static FileSystemAccessRule FullAccess(SecurityIdentifier account) => new(account, FileSystemRights.FullControl,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);

    /// <summary>Volume and file number. A new folder gets another one, even with the same name.</summary>
    private static string Identify(int status, SafeFileHandle folder) => status == 0
        ? Convert.ToHexString(WindowsFiles.Query(folder, IdInfo, 24))
        : throw new IOException($"Windows refused the folder (0x{status:X8}).");

    /// <summary>The system call that creates a folder and returns it open in one step.</summary>
    private static int Open(string path, uint access, uint disposition, byte[]? security, out SafeFileHandle folder)
    {
        string name = @"\??\" + Path.GetFullPath(path);
        ushort bytes = checked((ushort)(name.Length * sizeof(char)));
        var text = GCHandle.Alloc(name, GCHandleType.Pinned);
        var rights = GCHandle.Alloc(security, GCHandleType.Pinned);
        var counted = GCHandle.Alloc(new NativeName { Used = bytes, Size = bytes, Start = text.AddrOfPinnedObject() }, GCHandleType.Pinned);
        try
        {
            var place = new NativePlace
            {
                Size = Marshal.SizeOf<NativePlace>(), FullName = counted.AddrOfPinnedObject(), Rights = rights.AddrOfPinnedObject(),
            };
            return Exports.NtCreateFile(out folder, access, ref place, out _, 0, 0, ShareReadWrite, disposition, Options, 0, 0);
        }
        finally
        {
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
    private delegate int NtCreateFileCall(out SafeFileHandle folder, uint access, ref NativePlace place, out NativeResult result,
        nint size, uint attributes, uint share, uint disposition, uint options, nint extra, uint extraLength);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool SetFileInformationCall(SafeFileHandle folder, int kind, byte[] value, uint size);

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
