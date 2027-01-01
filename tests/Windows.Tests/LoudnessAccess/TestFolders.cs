using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.Windows.Tests.LoudnessAccess;

/// <summary>
/// Real folders: the chosen one with one file in a folder below it, and beside it a folder nobody chose with a file of the same name.
/// </summary>
internal sealed class TestFolders : IChosenFolder, IDisposable
{
    public const string FileName = "Titel.wav";
    public const string FolderName = "Album";
    private readonly List<string> drives = [];
    private readonly List<string> junctions = [];

    public TestFolders()
    {
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(Outside);
        File.WriteAllBytes(AudioFile, Inside);
        File.WriteAllBytes(Path.Combine(Outside, FileName), Secret);
        Current = LoudnessFileAccess.Choose(Chosen).Folder;
    }

    public static byte[] Inside => [1, 2, 3, 4, 5];

    public static byte[] Secret => [9, 9, 9];

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"wavelab-l2-{Guid.NewGuid():N}");

    public string Chosen => Path.Combine(Root, "Musik");

    public string Folder => Path.Combine(Chosen, FolderName);

    public string AudioFile => Path.Combine(Folder, FileName);

    public string Outside => Path.Combine(Root, "Privat");

    public ChosenFolder? Current { get; set; }

    public void Junction(string link, string target)
    {
        Run("cmd.exe", "/c", "mklink", "/J", link, target);
        junctions.Add(link);
    }

    public static void HardLink(string link, string target) => Run("cmd.exe", "/c", "mklink", "/H", link, target);

    /// <summary>Another drive letter for the root.</summary>
    public string Substitute()
    {
        var used = Environment.GetLogicalDrives().Select(drive => drive[0]).ToHashSet();
        string letter = $"{Enumerable.Range('G', 20).Select(code => (char)code).First(code => !used.Contains(code))}:";
        Run("subst.exe", letter, Root);
        drives.Add(letter);
        return letter + '\\';
    }

    /// <summary>
    /// The running totals of the SMB client of Windows since its start: connections, failed ones, requests and bytes. They only grow,
    /// so they also keep a short contact between two readings.
    /// </summary>
    public static List<(string Name, long Total)> ShareTotals()
    {
        List<(string, long)> totals = [];
        foreach (string line in Run("net.exe", "statistics", "workstation").Split(Environment.NewLine))
        {
            int end = line.LastIndexOf(' ') + 1;
            if (long.TryParse(line[end..], out long total))
                totals.Add((line[..end].Trim(), total));
        }

        return totals;
    }

    public void Dispose()
    {
        foreach (string drive in drives)
            Run("subst.exe", drive, "/D");
        // Each junction on its own, because the recursive deletion fails on them. What a link points to stays.
        junctions.ForEach(Directory.Delete);
        Directory.Delete(Root, recursive: true);
    }

    private static string Run(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool), arguments) { RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }
}

/// <summary>The real system calls, with something happening between them or with one answer replaced.</summary>
internal sealed class StagedFiles : WindowsFiles
{
    public Action<string> BeforeOpen { get; init; } = _ => { };

    public Action<string> AfterOpen { get; init; } = _ => { };

    public Func<string, string>? DriveTarget { get; init; }

    public Func<FileFacts, FileFacts> Facts { get; init; } = facts => facts;

    public List<string> Opened { get; } = [];

    /// <summary>The name and the status of each opening, as Windows reports it.</summary>
    public List<string> Statuses { get; } = [];

    public override string ReadDriveTarget(string drive) => DriveTarget is { } target ? target(drive) : base.ReadDriveTarget(drive);

    public override int Open(SafeFileHandle? parent, string name, bool isFolder, out SafeFileHandle handle)
    {
        BeforeOpen(name);
        Opened.Add(name);
        int status = base.Open(parent, name, isFolder, out handle);
        Statuses.Add($"{name} {status:X8}");
        AfterOpen(name);
        return status;
    }

    public override FileFacts Inspect(SafeFileHandle handle) => Facts(base.Inspect(handle));
}
