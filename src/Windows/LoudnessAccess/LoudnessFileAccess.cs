using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

[assembly: InternalsVisibleTo("Windows.Tests")]
[assembly: SupportedOSPlatform("windows")]

namespace WaveLab.Mcp.Windows.LoudnessAccess;

/// <summary>
/// Opens files inside the chosen folder. It starts at the volume and opens every folder on its own, relative to the folder checked
/// before it. What is read comes only from the checked handle. There is no second way over the full path.
/// </summary>
public sealed class LoudnessFileAccess : IAudioFileAccess
{
    private const string LocalVolume = @"\Device\HarddiskVolume";
    private const uint OnDemandTag = 0x9000001A;
    private const uint OnDemandVariants = 0xF000;

    // Offline, recall on open and recall on data access: reading would fetch the content from elsewhere.
    private const uint NotLocalAttributes = 0x1000 | 0x40000 | 0x400000;
    private const uint ReparsePoint = 0x400;
    private readonly IChosenFolder folder;
    private readonly WindowsFiles files;

    public LoudnessFileAccess(IChosenFolder folder) : this(folder, new WindowsFiles())
    {
    }

    internal LoudnessFileAccess(IChosenFolder folder, WindowsFiles files)
    {
        this.folder = folder;
        this.files = files;
    }

    /// <summary>For the bridge app's folder dialog only. Returns either the checked folder or the reason it was refused.</summary>
    public static (ChosenFolder? Folder, FolderChoiceFailure? Failure) Choose(string path) => Choose(path, new WindowsFiles());

    internal static (ChosenFolder? Folder, FolderChoiceFailure? Failure) Choose(string path, WindowsFiles files)
    {
        string normalized = path.Replace('/', '\\');
        if (IsUnc(normalized))
            return (null, FolderChoiceFailure.Network);
        string trimmed = Path.TrimEndingDirectorySeparator(normalized);
        LocalPath? chosen = LocalPath.Parse(trimmed);
        if (chosen is null && !IsDriveRoot(normalized))
            return (null, FolderChoiceFailure.Unusable);

        // Query the DOS device mapping, not the filesystem. Use this same target if we open the local volume.
        string volume = files.ReadDriveTarget(chosen?.Drive ?? normalized[..2].ToUpperInvariant());
        if (IsNetworkTarget(volume))
            return (null, FolderChoiceFailure.Network);
        if (chosen is null)
            return (null, FolderChoiceFailure.WholeDrive);
        using Entry entry = OpenFromVolume(files, chosen, volume, CancellationToken.None);
        return entry.Identity is { } identity ? (new ChosenFolder(trimmed, identity), null) : (null, FolderChoiceFailure.Unusable);
    }

    private static bool IsUnc(string path) => path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
        || (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal)
            && !path.StartsWith(@"\\.\", StringComparison.Ordinal));

    private static bool IsDriveRoot(string path) => path.Length == 3 && path[2] == '\\'
        && char.IsAsciiLetter(path[0]) && path[1] == ':';

    private static bool IsNetworkTarget(string volume) => volume.StartsWith(@"\Device\Mup\", StringComparison.OrdinalIgnoreCase)
        || volume.StartsWith(@"\Device\LanmanRedirector\", StringComparison.OrdinalIgnoreCase)
        || volume.StartsWith(@"\Device\WebDavRedirector\", StringComparison.OrdinalIgnoreCase)
        || volume.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase);

    public AudioFileOpening Open(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (folder.Current is not { } current || LocalPath.Parse(current.Path) is not { } chosen)
            return new AudioFileOpening(null, new MeasurementFailure(ErrorCode.MeasurementOff, null));
        if (LocalPath.Parse(path)?.Below(chosen) is not { } names)
            return new AudioFileOpening(null, NotAllowed);

        // Gone, no longer usable or another folder than the user chose: measuring is off. The details are only for the bridge app.
        Entry start = OpenFromVolume(files, chosen, files.ReadDriveTarget(chosen.Drive), cancellationToken);
        if (start.Identity != current.Identity)
        {
            start.Dispose();
            return new AudioFileOpening(null, new MeasurementFailure(ErrorCode.MeasurementOff, null));
        }
        Entry file = Walk(files, start, names, leadsToFile: true, cancellationToken);
        return file.Failure is { } failure
            ? new AudioFileOpening(null, failure)
            : new AudioFileOpening(new AudioFileStream(new FileStream(file.Handle, FileAccess.Read, bufferSize: 0)), null);
    }

    private static MeasurementFailure NotAllowed => new(ErrorCode.PathNotAllowed, null);

    private static Entry OpenFromVolume(WindowsFiles files, LocalPath path, string volume, CancellationToken cancellationToken)
    {
        // The volume itself is opened by its name, so a drive letter that changes its meaning later has no influence.
        bool local = volume.StartsWith(LocalVolume, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(volume.AsSpan(LocalVolume.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _);
        return local
            ? Walk(files, OpenChecked(files, null, volume + '\\', isFolder: true), path.Names, leadsToFile: false, cancellationToken)
            : new Entry(new SafeFileHandle(), null, NotAllowed);
    }

    /// <summary>Takes over the start and closes each folder once the next one is open. Ends at the first failure.</summary>
    private static Entry Walk(WindowsFiles files, Entry start, string[] names, bool leadsToFile, CancellationToken cancellationToken)
    {
        Entry current = start;
        for (int i = 0; i < names.Length && current.Failure is null; i++)
        {
            using Entry parent = current;
            cancellationToken.ThrowIfCancellationRequested();
            current = OpenChecked(files, parent.Handle, names[i], isFolder: !leadsToFile || i < names.Length - 1);
        }
        return current;
    }

    private static Entry OpenChecked(WindowsFiles files, SafeFileHandle? parent, string name, bool isFolder)
    {
        int status = files.Open(parent, name, isFolder, out SafeFileHandle handle);
        Entry entry = status == 0 ? Check(files, handle, isFolder)
            : new Entry(handle, null, new MeasurementFailure(ErrorCode.FileUnavailable, ReasonFor(status)));
        if (entry.Failure is not null)
            entry.Dispose();
        return entry;
    }

    private static Entry Check(WindowsFiles files, SafeFileHandle handle, bool isFolder)
    {
        try
        {
            FileFacts facts = files.Inspect(handle);
            if ((facts.Attributes & NotLocalAttributes) != 0 || (facts.ReparseTag & ~OnDemandVariants) == OnDemandTag)
                return new Entry(handle, null, new MeasurementFailure(ErrorCode.FileUnavailable, ErrorReason.NotLocal));
            // A second hard link is another name of the same content, possibly outside the chosen folder.
            if ((facts.Attributes & ReparsePoint) != 0 || (!isFolder && facts.Links > 1))
                return new Entry(handle, null, NotAllowed);
            return new Entry(handle, facts.Identity, null);
        }
        catch (IOException)
        {
            return new Entry(handle, null, new MeasurementFailure(ErrorCode.FileUnavailable, ErrorReason.ReadFailed));
        }
    }

    internal static ErrorReason ReasonFor(int status) => (uint)status switch
    {
        // no such file, name invalid, name not found, path not found, delete pending, is a folder, is no folder
        0xC000000F or 0xC0000033 or 0xC0000034 or 0xC000003A or 0xC0000056 or 0xC00000BA or 0xC0000103 => ErrorReason.NotFound,
        0xC0000043 => ErrorReason.InUse,
        _ => ErrorReason.ReadFailed,
    };

    /// <summary>An open and checked file or folder with its identity, or the failure and a closed handle.</summary>
    private sealed record Entry(SafeFileHandle Handle, string? Identity, MeasurementFailure? Failure) : IDisposable
    {
        public void Dispose() => Handle.Dispose();
    }
}
