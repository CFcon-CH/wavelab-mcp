using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>The real platform of this computer, with single answers replaced and every step visible to a test.</summary>
internal sealed class FaultyPlatform : IHostPlatform
{
    public static readonly IHostPlatform Real = OperatingSystem.IsLinux() ? new PortablePlatform() : HostPlatforms.Detect();

    /// <summary>Called with the step and the file name. Throwing here makes the step fail.</summary>
    public Action<string> Step { get; set; } = _ => { };

    public Func<string, FileMode, FileStream> Opening { get; set; } = Real.Open;
    public Func<string, string, RenameOutcome> Renaming { get; set; } = Real.Rename;
    public Func<string, bool> Absence { get; set; } = Real.IsAbsent;
    public Func<string, bool> Trust { get; set; } = Real.IsTrusted;
    public Func<string, long> Space { get; set; } = Real.FreeBytes;

    /// <summary>Replaces the process list. The real one is tested separately.</summary>
    public HashSet<int> AbsentProcesses { get; } = [];

    public int Opened { get; private set; }

    /// <summary>The file name. The two setup files carry a random number and are told apart by their folder.</summary>
    public static string Label(string path)
    {
        string name = Path.GetFileName(path);
        return name.StartsWith("setup-", StringComparison.Ordinal) ? $"setup of {new FileInfo(path).Directory!.Parent!.Name}" : name;
    }

    public IDisposable? TryOwn(SessionFolders folders)
    {
        Step("own");
        return Real.TryOwn(folders);
    }

    public void CreateFolder(string path)
    {
        Step($"create {Label(path)}");
        Real.CreateFolder(path);
    }

    public bool IsTrusted(string folder) => Trust(folder);

    public long FreeBytes(string folder) => Space(folder);

    public FileStream Open(string path, FileMode mode)
    {
        Opened++;
        Step($"open {Label(path)}");
        return Opening(path, mode);
    }

    public void Flush(FileStream file)
    {
        string name = Label(file.Name);
        Step($"written {name}");
        Real.Flush(file);
        Step($"synced {name}");
    }

    public RenameOutcome Rename(string source, string target)
    {
        Step($"renaming {Label(target)}");
        var outcome = Renaming(source, target);
        Step($"renamed {Label(target)}");
        return outcome;
    }

    public bool IsAbsent(string path) => Absence(path);

    public bool ProvesProcessAbsent(int processId) => AbsentProcesses.Contains(processId);
}

/// <summary>Stops in the middle of a write, like a full drive or a process that ends right there.</summary>
internal sealed class TornStream(string path, FileMode mode, Action stop) : FileStream(path, mode, FileAccess.ReadWrite, FileShare.None, 0)
{
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        base.Write(buffer[..(buffer.Length / 2)]);
        stop();
    }
}
