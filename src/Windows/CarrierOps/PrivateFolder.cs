using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using static WaveLab.Mcp.Windows.CarrierOps.FolderEntry;

namespace WaveLab.Mcp.Windows.CarrierOps;

/// <summary>
/// Creates a folder exclusively, and writes, reads and deletes only in that one. The usual calls accept an existing folder, follow
/// links in the path and take whatever has the name by then. Here every name is opened inside the folder that was checked just
/// before, so a path that changes meanwhile leads nowhere else.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PrivateFolder
{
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
        int status = Open(parent, Path.GetFileName(path), Traverse, CreateNew, null, rights, out var folder);
        using (folder)
            return status == NameTaken ? null : Identify(Require(status, folder));
    }

    /// <summary>Creates a file in the folder with this identity and opens it for writing. Nobody else can open it meanwhile.</summary>
    /// <returns>Null if the path no longer leads to this folder or the name is taken. Then nothing was changed.</returns>
    public static FileStream? CreateFile(string path, string identity, string name)
    {
        using var folder = OpenOwn(path, identity, Traverse);
        if (folder is null)
            return null;
        int status = Open(folder, name, WriteData, CreateNew, FileShare.None, null, out var file);
        return status == NameTaken ? null : new FileStream(Require(status, file), FileAccess.Write);
    }

    /// <summary>Opens a file in the folder with this identity for reading.</summary>
    /// <param name="share">What others may do with the file while it is open.</param>
    /// <returns>Null if the path no longer leads to this folder, or if the name belongs to a link or a folder.</returns>
    /// <exception cref="FileNotFoundException">Nothing in the folder has this name.</exception>
    public static FileStream? ReadFile(string path, string identity, string name, FileShare share)
    {
        using var folder = OpenOwn(path, identity, Traverse);
        if (folder is null)
            return null;
        int status = Open(folder, name, ReadData, OpenExisting, share, null, out var file);
        if (status == NameMissing)
            throw new FileNotFoundException("Nothing in the folder has this name.", name);
        if (IsPlainFile(Require(status, file)))
            return new FileStream(file, FileAccess.Read);
        file.Dispose();
        return null;
    }

    /// <summary>
    /// Deletes the own files in the folder and then the folder, if the path still leads to the folder with this identity and no
    /// parent is a link. Links and folders inside stay, as does a file that is in use.
    /// </summary>
    /// <param name="isOwn">Decides by the name of a file. Not asked if another folder is there.</param>
    /// <returns>False if another folder is there, then nothing was changed, or if something is left in the folder.</returns>
    public static bool Remove(string path, string identity, Func<string, bool> isOwn)
    {
        using var folder = OpenOwn(path, identity, ReadData | DeleteEntry);
        if (folder is null)
            return false;
        // The path only supplies names. What is deleted is looked up in the open folder.
        foreach (string name in Directory.GetFiles(path).Select(file => Path.GetFileName(file)).Where(isOwn))
            DeleteFile(folder, name);
        return Delete(folder);
    }

    /// <summary>Null if the path leads to another folder or over a link. The folder cannot be replaced while it is open.</summary>
    private static SafeFileHandle? OpenOwn(string path, string identity, uint access)
    {
        using var parent = OpenParent(path, OpenExisting, null);
        if (parent is null)
            return null;
        var folder = OpenFolder(parent, Path.GetFileName(path), access, OpenExisting, null);
        if (!IsLink(folder) && Identify(folder) == identity)
            return folder;
        folder.Dispose();
        return null;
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
        Require(Open(parent, name, access, disposition, null, rights, out var folder), folder);

    private static void DeleteFile(SafeFileHandle folder, string name)
    {
        int status = Open(folder, name, DeleteEntry, OpenExisting, FileShare.ReadWrite | FileShare.Delete, null, out var file);
        using (file)
        {
            if (status == 0 && IsPlainFile(file))
                Delete(file);
        }
    }

    private static FileSystemAccessRule FullAccess(SecurityIdentifier account) => new(account, FileSystemRights.FullControl,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);
}
