using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.Session.Ownership.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsPlatform : IHostPlatform
{
    // PROCESSENTRY32W of a 64-bit process: size at 0, process number at 8.
    private const int EntrySize = 568;
    private const int EntryProcessId = 8;

    /// <summary>Only the creator owns the mutex. A thread never waits for it, so no thread can abandon it.</summary>
    public IDisposable? TryOwn(SessionFolders folders)
    {
        var mutex = new Mutex(initiallyOwned: false, MutexName(folders.TargetVersion), out bool created);
        if (created)
            return mutex;
        mutex.Dispose();
        return null;
    }

    internal static string MutexName(string targetVersion)
    {
        using var user = WindowsIdentity.GetCurrent();
        return $@"Local\CFcon.WaveLabMcp.{user.User}.{targetVersion}";
    }

    public void CreateFolder(string path) => Directory.CreateDirectory(path);

    public bool IsTrusted(string folder)
    {
        var drive = new DriveInfo(folder);
        return $"{drive.DriveType} {drive.DriveFormat}" == "Fixed NTFS";
    }

    public long FreeBytes(string folder) => new DriveInfo(folder).AvailableFreeSpace;

    public FileStream Open(string path, FileMode mode) => new(path, mode, FileAccess.ReadWrite, FileShare.None, bufferSize: 0);

    public void Flush(FileStream file) => RandomAccess.FlushToDisk(file.SafeFileHandle);

    public RenameOutcome Rename(string source, string target)
    {
        if (WindowsNative.MoveFile(source, target, WindowsNative.WriteThrough))
            return RenameOutcome.Done;
        return Marshal.GetLastPInvokeError() == WindowsNative.SharingViolation ? RenameOutcome.Busy : RenameOutcome.Failed;
    }

    public bool IsAbsent(string path) => WindowsNative.GetFileAttributes(path) == WindowsNative.InvalidAttributes
        && Marshal.GetLastPInvokeError() == WindowsNative.FileNotFound;

    public bool ProvesProcessAbsent(int processId)
    {
        using var snapshot = new SafeFileHandle(WindowsNative.CreateSnapshot(WindowsNative.SnapshotProcesses, 0), ownsHandle: true);
        var found = new HashSet<int>();
        byte[] entry = new byte[EntrySize];
        BinaryPrimitives.WriteInt32LittleEndian(entry, EntrySize);
        // A failed snapshot is an invalid handle. The first read then ends with another code than "no more files".
        bool more = WindowsNative.FirstProcess(snapshot, entry);
        while (more)
        {
            found.Add(BinaryPrimitives.ReadInt32LittleEndian(entry.AsSpan(EntryProcessId)));
            more = WindowsNative.NextProcess(snapshot, entry);
        }
        return ListProvesAbsent(found, Marshal.GetLastPInvokeError(), Environment.ProcessId, processId);
    }

    /// <summary>Only a complete list counts, and a complete list contains the process that reads it.</summary>
    internal static bool ListProvesAbsent(IReadOnlySet<int> found, int lastError, int ownId, int processId) =>
        lastError == WindowsNative.NoMoreFiles && found.Contains(ownId) && !found.Contains(processId);
}
