using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WaveLab.Mcp.Session.Ownership.MacOS;

[SupportedOSPlatform("macos")]
internal sealed class MacPlatform : IHostPlatform
{
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateFolder = PrivateFile | UnixFileMode.UserExecute;

    public IDisposable? TryOwn(SessionFolders folders)
    {
        int status = MacNative.SessionGetInfo(MacNative.CallerSession, out uint session, out _);
        return Own(folders, SessionLock(status, session));
    }

    /// <summary>One lock file per login session. It is never deleted, without a lock it means nothing.</summary>
    internal static string SessionLock(int status, uint session)
    {
        if (status != 0 || session == 0)
            throw new InvalidOperationException("The login session is unknown.");
        return string.Create(CultureInfo.InvariantCulture, $"{session}.lock");
    }

    internal FileStream? Own(SessionFolders folders, string lockName)
    {
        CreateFolder(folders.Journal);
        CreateFolder(folders.Ownership);
        return SessionFolders.IsTrusted(this, folders.Ownership)
            ? Open(Path.Combine(folders.Ownership, lockName), FileMode.OpenOrCreate) : null;
    }

    public void CreateFolder(string path) => Directory.CreateDirectory(path, PrivateFolder);

    /// <summary>With these rights only the owner of the folder can create a file in it.</summary>
    public bool IsTrusted(string folder)
    {
        var drive = new DriveInfo(folder);
        return $"{drive.DriveFormat} {File.GetUnixFileMode(folder):D}" == $"apfs {PrivateFolder:D}";
    }

    public long FreeBytes(string folder) => new DriveInfo(folder).AvailableFreeSpace;

    /// <summary>
    /// .NET ignores most failures of its own lock and can be told not to lock at all. Only the call made here counts.
    /// The lock belongs to the open file, so the system releases it after a crash.
    /// </summary>
    public FileStream Open(string path, FileMode mode)
    {
        var file = new FileStream(path, new FileStreamOptions
        {
            Mode = mode, Access = FileAccess.ReadWrite, Share = FileShare.None, BufferSize = 0, UnixCreateMode = CreateMode(mode),
        });
        try
        {
            Require(MacNative.Lock(file.SafeFileHandle, MacNative.LockExclusiveNow));
            return file;
        }
        catch (IOException)
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>.NET refuses a mode for files that must already exist.</summary>
    private static UnixFileMode? CreateMode(FileMode mode) => mode == FileMode.Open ? null : PrivateFile;

    /// <summary>.NET would fall back to fsync, which does not reach the platters.</summary>
    public void Flush(FileStream file) => Require(MacNative.Control(file.SafeFileHandle, MacNative.FullSync));

    public RenameOutcome Rename(string source, string target) =>
        MacNative.Rename(source, target, MacNative.RenameExclusive) == 0 ? RenameOutcome.Done : RenameOutcome.Failed;

    public bool IsAbsent(string path) =>
        MacNative.ReadLink(path, new byte[1], 1) < 0 && Marshal.GetLastPInvokeError() == MacNative.NoEntry;

    public bool ProvesProcessAbsent(int processId) =>
        MacNative.Signal(processId, 0) != 0 && Marshal.GetLastPInvokeError() == MacNative.NoSuchProcess;

    private static void Require(int result)
    {
        if (result < 0)
            throw new IOException($"The system refused the call, error {Marshal.GetLastPInvokeError()}.");
    }
}
