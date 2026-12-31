namespace WaveLab.Mcp.Session.Ownership;

/// <summary>
/// The few operating system calls whose guarantees .NET does not pass on. Anything that cannot be proven is refused
/// or thrown, never guessed.
/// </summary>
public interface IHostPlatform
{
    /// <summary>
    /// Takes the ownership of this user, login session and target version without waiting. Null if another bridge has it.
    /// Any exception also means: not acquired.
    /// </summary>
    IDisposable? TryOwn(SessionFolders folders);

    /// <summary>Creates a folder for this user only. An existing folder stays as it is.</summary>
    void CreateFolder(string path);

    /// <summary>Local drive with the supported file system, and no access for other users where S2b sets the rights.</summary>
    bool IsTrusted(string folder);

    long FreeBytes(string folder);

    /// <summary>Opens for reading and writing and keeps every other process out until it is closed. Throws if that fails.</summary>
    FileStream Open(string path, FileMode mode);

    /// <summary>Returns only after the device has confirmed the content. Throws otherwise.</summary>
    void Flush(FileStream file);

    /// <summary>Exactly one attempt that never replaces an existing file.</summary>
    RenameOutcome Rename(string source, string target);

    /// <summary>True only if the system reports that there is no such name. Any other failure is no proof.</summary>
    bool IsAbsent(string path);

    /// <summary>True only if the system shows that no process has this number. A different start time is no proof.</summary>
    bool ProvesProcessAbsent(int processId);
}
