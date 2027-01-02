using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using static WaveLab.Mcp.Windows.CarrierOps.FolderEntry;

namespace WaveLab.Mcp.Windows.CarrierOps;

/// <summary>
/// A folder that was created exclusively and stays open until it is released. Windows refuses to rename, replace or delete an open
/// folder and its parents, so the path leads to this folder for every program, without a check before each access. Files are opened
/// inside the open folder, never by their path.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PrivateFolder : IDisposable
{
    private readonly string path;
    private readonly string identity;
    private readonly SafeFileHandle held;

    private PrivateFolder(string path, SafeFileHandle held)
    {
        this.path = path;
        this.held = held;
        identity = Identify(held);
    }

    /// <summary>
    /// Creates a folder and its missing parents for the current user and the system only, without inherited rights. Existing
    /// parents stay as they are.
    /// </summary>
    /// <param name="path">A full path on a drive.</param>
    /// <returns>
    /// The new folder, held from its creation on. Null if the name is taken or a parent is a link. Then nothing was changed there.
    /// </returns>
    public static PrivateFolder? Create(string path)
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
        return status == NameTaken ? null : new PrivateFolder(path, Require(status, folder));
    }

    /// <summary>Creates a file in the folder and opens it for writing. Nobody else can open it meanwhile.</summary>
    /// <returns>Null if the name is taken. Then nothing was changed.</returns>
    public FileStream? CreateFile(string name)
    {
        int status = Open(held, name, WriteData, CreateNew, FileShare.None, null, out var file);
        return status == NameTaken ? null : new FileStream(Require(status, file), FileAccess.Write);
    }

    /// <summary>Opens a file in the folder for reading.</summary>
    /// <param name="share">What others may do with the file while it is open.</param>
    /// <returns>Null if the name belongs to a link or a folder.</returns>
    /// <exception cref="FileNotFoundException">Nothing in the folder has this name.</exception>
    public FileStream? ReadFile(string name, FileShare share)
    {
        int status = Open(held, name, ReadData, OpenExisting, share, null, out var file);
        if (status == NameMissing)
            throw new FileNotFoundException("Nothing in the folder has this name.", name);
        if (IsPlainFile(Require(status, file)))
            return new FileStream(file, FileAccess.Read);
        file.Dispose();
        return null;
    }

    /// <summary>
    /// Ends the hold, then deletes the own files in the folder and the folder itself. Deleting needs another access, which the hold
    /// refuses to everybody, so the path is checked again: it must lead to this folder and over no link. Links and folders inside
    /// stay, as does a file that is in use. It can be repeated.
    /// </summary>
    /// <param name="isOwn">Decides by the name of a file. Not asked if another folder is there.</param>
    /// <returns>False if another folder is there, then nothing was changed, or if something is left in the folder.</returns>
    public bool Remove(Func<string, bool> isOwn)
    {
        held.Dispose();
        using var folder = OpenOwn();
        if (folder is null)
            return false;
        // The path only supplies names. What is deleted is looked up in the open folder.
        foreach (string name in Directory.GetFiles(path).Select(file => Path.GetFileName(file)).Where(isOwn))
            DeleteFile(folder, name);
        return Delete(folder);
    }

    /// <summary>Ends the hold and deletes nothing.</summary>
    public void Dispose() => held.Dispose();

    /// <summary>Null if the path leads to another folder or over a link. The folder cannot be replaced while it is open.</summary>
    private SafeFileHandle? OpenOwn()
    {
        using var parent = OpenParent(path, OpenExisting, null);
        if (parent is null)
            return null;
        var folder = OpenFolder(parent, Path.GetFileName(path), ReadData | DeleteEntry, OpenExisting, null);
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
