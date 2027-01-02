using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Live;

/// <summary>
/// The new folder of one order, held open by the system. Until it is released nobody can rename, replace or delete it or one of its
/// parents, so its path leads to this folder for everybody. Files are opened in the held folder itself.
/// </summary>
/// <param name="CreateFile">Creates the file with this name and opens it for writing. Null if the name is taken.</param>
/// <param name="ReadFile">
/// Opens the file with this name for reading. Null if the name belongs to a link or a folder. Throws
/// <see cref="FileNotFoundException"/> only if nothing in the folder has the name.
/// </param>
/// <param name="Remove">
/// Releases the folder, deletes the files with an own name and then the folder, if the path still leads to it. Links and folders
/// inside stay. False if another folder is there, then nothing is deleted, or if something is left. It can be repeated.
/// </param>
/// <param name="Release">Ends the hold and deletes nothing.</param>
public sealed record HeldFolder(Func<string, Stream?> CreateFile, Func<string, FileShare, Stream?> ReadFile,
    Func<Func<string, bool>, bool> Remove, Action Release);

/// <summary>
/// The private folder of one order, below a root that only the bridge uses. All names come from the bridge. Every folder that is
/// still there when the next order starts is a leftover, so a crash needs no list of its own. Unknown content is never deleted.
/// </summary>
public sealed class CarrierWorkspace : IDisposable
{
    /// <summary>Start values. One order needs about 0.3 MB, so the number is normally reached first.</summary>
    public const int MaxLeftovers = 20;
    public const long MaxLeftoverBytes = 50 * 1024 * 1024;

    private const string CarrierName = "carrier.wav";
    private const string ScriptName = "order.js";
    private const string ResponseName = "response.wav";

    // Seen in the lab: a view file beside each input, and a copy of the input with a random name.
    private const string ViewFileName = CarrierName + ".vs";
    private const string TemporaryEnding = ".$$$";
    private readonly HashSet<string> recorded = new(StringComparer.Ordinal);
    private readonly HeldFolder held;

    private CarrierWorkspace(string folder, HeldFolder held)
    {
        Folder = folder;
        this.held = held;
    }

    public string Folder { get; }

    public string CarrierFile => Path.Combine(Folder, CarrierName);

    public string ScriptFile => Path.Combine(Folder, ScriptName);

    public string ResponseFile => Path.Combine(Folder, ResponseName);

    /// <summary>
    /// Conflict: the target exists, or a part of the path leads elsewhere. NotDispatched: too many leftovers (see
    /// <see cref="IsBlocked"/>), or the system refused. No existing entry is changed in either case.
    /// </summary>
    /// <param name="create">
    /// Creates the folder with access for the current user only and holds it from then on. Null if the name is taken, even by an
    /// empty folder, or if a parent is a link. Missing parents are created as well, but nothing behind a link.
    /// </param>
    public static ErrorCode? Create(string root, Guid requestId, Func<string, HeldFolder?> create, out CarrierWorkspace? workspace)
    {
        string folder = Path.Combine(Path.GetFullPath(root), requestId.ToString("N"));
        CarrierWorkspace? created = null;
        ErrorCode? failure = Attempt(() => Prepare(folder, create, out created));
        workspace = created;
        return failure;
    }

    /// <summary>True if the leftovers reached a limit or cannot be read. Only a person can lift this block.</summary>
    public static bool IsBlocked(string root) => Attempt(() => Measure(new DirectoryInfo(root))) is not null;

    /// <summary>Conflict: the name is taken.</summary>
    public ErrorCode? WriteCarrier(byte[] content) => Attempt(() => WriteNew(CarrierName, content));

    /// <inheritdoc cref="WriteCarrier"/>
    public ErrorCode? WriteScript(byte[] content) => Attempt(() => WriteNew(ScriptName, content));

    /// <summary>Must succeed before the execution. A file that is already there is never read as an answer.</summary>
    public ErrorCode? ExpectResponse() => Attempt(ReserveResponse);

    /// <summary>
    /// Deletes recorded files and the known by-products in this folder, then the folder if it is empty. Call it only after the
    /// last platform call has returned and the script is released. It ends the hold, so afterwards it can only be repeated.
    /// </summary>
    /// <returns>False if the folder stays as a leftover.</returns>
    public bool CleanUp() => Attempt(RemoveOwn) is null;

    /// <summary>Ends the hold without deleting anything. Needed only if the folder has to stay as a leftover without a clean-up.</summary>
    public void Dispose() => held.Release();

    /// <summary>Others can only read the script while it is open.</summary>
    internal Stream? OpenScript() => held.ReadFile(ScriptName, FileShare.Read);

    internal Stream? OpenResponse(FileShare share) => held.ReadFile(ResponseName, share);

    /// <summary>Runs one step on the disk. A refusal of the system before the execution means that nothing was dispatched.</summary>
    internal static ErrorCode? Attempt(Func<ErrorCode?> step)
    {
        try
        {
            return step();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ErrorCode.NotDispatched;
        }
    }

    private static ErrorCode? Prepare(string folder, Func<string, HeldFolder?> create, out CarrierWorkspace? workspace)
    {
        workspace = null;
        if (ReadAttributes(folder) is not null || IsRedirected(folder))
            return ErrorCode.Conflict;
        if (IsBlocked(Path.GetDirectoryName(folder)!))
            return ErrorCode.NotDispatched;
        // The name or a parent can have changed since the checks above, so the system checks both again while it creates.
        if (create(folder) is not { } held)
            return ErrorCode.Conflict;
        workspace = new CarrierWorkspace(folder, held);
        return null;
    }

    private static ErrorCode? Measure(DirectoryInfo root)
    {
        if (!root.Exists)
            return null;
        if (root.EnumerateFileSystemInfos().Count() >= MaxLeftovers)
            return ErrorCode.NotDispatched;
        var everything = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return root.EnumerateFiles("*", everything).Sum(file => file.Length) >= MaxLeftoverBytes ? ErrorCode.NotDispatched : null;
    }

    private ErrorCode? WriteNew(string name, byte[] content)
    {
        using var file = held.CreateFile(name);
        if (file is null)
            return ErrorCode.Conflict;
        recorded.Add(name);
        file.Write(content);
        return null;
    }

    private ErrorCode? ReserveResponse()
    {
        try
        {
            OpenResponse(FileShare.ReadWrite | FileShare.Delete)?.Dispose();
            return ErrorCode.Conflict;
        }
        catch (FileNotFoundException)
        {
            recorded.Add(ResponseName);
            return null;
        }
    }

    private ErrorCode? RemoveOwn()
    {
        if (ReadAttributes(Folder) is null)
            return null;
        // Fails as long as anything is left.
        return held.Remove(IsOwn) ? null : ErrorCode.Conflict;
    }

    private bool IsOwn(string name) =>
        recorded.Contains(name) || name == ViewFileName || name.EndsWith(TemporaryEnding, StringComparison.Ordinal);

    private static bool IsRedirected(string path)
    {
        for (string? part = path; part is not null; part = Path.GetDirectoryName(part))
        {
            if (ReadAttributes(part) is { } found && found.HasFlag(FileAttributes.ReparsePoint))
                return true;
        }
        return false;
    }

    /// <summary>Of the entry itself, never of the target of a link. Null only if the system says that nothing is there.</summary>
    private static FileAttributes? ReadAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
