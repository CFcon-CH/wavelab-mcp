using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>
/// Lets the neutral part run on Linux, where the bridge itself is not supported. It is no evidence for the guarantees of
/// Windows or macOS.
/// </summary>
internal sealed class PortablePlatform : IHostPlatform
{
    public IDisposable? TryOwn(SessionFolders folders)
    {
        CreateFolder(folders.Ownership);
        try
        {
            return Open(Path.Combine(folders.Ownership, "1.lock"), FileMode.OpenOrCreate);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void CreateFolder(string path) => Directory.CreateDirectory(path);

    public bool IsTrusted(string folder) => Directory.Exists(folder);

    public long FreeBytes(string folder) => new DriveInfo(folder).AvailableFreeSpace;

    public FileStream Open(string path, FileMode mode) => new(path, mode, FileAccess.ReadWrite, FileShare.None, bufferSize: 0);

    public void Flush(FileStream file) => RandomAccess.FlushToDisk(file.SafeFileHandle);

    public RenameOutcome Rename(string source, string target)
    {
        try
        {
            File.Move(source, target, overwrite: false);
            return RenameOutcome.Done;
        }
        catch (IOException)
        {
            return RenameOutcome.Failed;
        }
    }

    public bool IsAbsent(string path) => !File.Exists(path) && Directory.Exists(Path.GetDirectoryName(path));

    public bool ProvesProcessAbsent(int processId) => !Directory.Exists($"/proc/{processId}");
}
