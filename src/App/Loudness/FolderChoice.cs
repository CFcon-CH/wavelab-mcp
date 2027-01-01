using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.App.Loudness;

/// <summary>
/// The one folder whose files may be measured, for the file access and for the switch of the bridge. Only the window changes it,
/// one change at a time. Path and identity are stored for the next start.
/// </summary>
internal sealed class FolderChoice : IChosenFolder, IMeasurementSwitch
{
    private readonly string file;
    private readonly Func<string, (ChosenFolder? Folder, FolderChoiceFailure? Failure)> check;
    private ChosenFolder? current;

    // False only if the file is known to be missing. File.Exists would also say so when the access is denied.
    private bool mayBeStored = true;

    // Not disposed, because a measurement may still use its token. Without a timer there is nothing to release.
    private CancellationTokenSource? selection;

    /// <summary>Takes over the stored choice if it is still the same folder. Otherwise measuring is off.</summary>
    /// <param name="check">Returns the folder as it is now or the reason why it cannot be chosen.</param>
    public FolderChoice(string file, Func<string, (ChosenFolder? Folder, FolderChoiceFailure? Failure)> check)
    {
        this.file = file;
        this.check = check;
        if (ReadStored() is { } stored)
            Use(stored);
    }

    public static string FileForThisUser => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CFcon", "WaveLabMcpMeasuring", "folder.txt");

    public ChosenFolder? Current => Volatile.Read(ref current);

    CancellationToken IMeasurementSwitch.Selection => Volatile.Read(ref selection)?.Token ?? new CancellationToken(canceled: true);

    /// <summary>Measuring is off although a choice is or may be stored. It may count again at the next start, for example with its drive.</summary>
    public bool HasUnusableStore => Current is null && mayBeStored;

    /// <summary>The last change could not be stored, so the next start does not know it.</summary>
    public bool IsUnsaved { get; private set; }

    /// <returns>Null if the folder is chosen now. After a refusal everything stays as it was.</returns>
    public FolderChoiceFailure? Choose(string path)
    {
        var (folder, failure) = check(path);
        if (folder is null)
            return failure;
        Use(folder);
        Store(() => Write(folder));
        return null;
    }

    public void TurnOff()
    {
        Volatile.Read(ref selection)?.Cancel();
        Volatile.Write(ref current, null);
        Store(Delete);
    }

    /// <summary>The order matters: nobody gets a valid token before the file access knows the folder it stands for.</summary>
    private void Use(ChosenFolder folder)
    {
        Volatile.Read(ref selection)?.Cancel();
        Volatile.Write(ref current, folder);
        Volatile.Write(ref selection, new CancellationTokenSource());
    }

    private ChosenFolder? ReadStored()
    {
        try
        {
            string[] stored = File.ReadAllLines(file);
            if (stored.Length != 2)
                return null;
            var folder = check(stored[0]).Folder;
            return folder?.Identity == stored[1] ? folder : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            mayBeStored = error is not (FileNotFoundException or DirectoryNotFoundException);
            return null;
        }
    }

    private void Write(ChosenFolder folder)
    {
        mayBeStored = true;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllLines(file, [folder.Path, folder.Identity]);
    }

    private void Delete()
    {
        try
        {
            File.Delete(file);
        }
        catch (DirectoryNotFoundException)
        {
            // Without its folder the file is missing as well, so nothing is stored.
        }
        mayBeStored = false;
    }

    private void Store(Action change)
    {
        try
        {
            change();
            IsUnsaved = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            IsUnsaved = true;
        }
    }
}
