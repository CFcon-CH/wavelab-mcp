using WaveLab.Mcp.Carrier.Live;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Tests.Live;

/// <summary>A real root beside the test program, because the temporary folder of macOS lies behind a link.</summary>
internal sealed class LiveFolders : IDisposable
{
    public LiveFolders() => Directory.CreateDirectory(Base);

    public string Base { get; } = Path.Combine(AppContext.BaseDirectory, $"live-{Guid.NewGuid():N}");

    public string Root => Path.Combine(Base, "orders");

    public Guid RequestId { get; } = Guid.NewGuid();

    public string Target => Path.Combine(Root, RequestId.ToString("N"));

    /// <summary>What the stand-in for the system reports about the folder at the target. A test changes it with the folder.</summary>
    public string Identity { get; set; } = "first";

    public ErrorCode? TryCreate(out CarrierWorkspace? workspace, Func<string, string?>? create = null) =>
        CarrierWorkspace.Create(Root, RequestId, new FolderCalls(create ?? CreateFolder, CreateFile, ReadFile, RemoveFolder), out workspace);

    public CarrierWorkspace Create()
    {
        Assert.Null(TryCreate(out var workspace));
        return workspace!;
    }

    /// <summary>Somebody moves the folder away and puts another one, or a link to another one, in its place.</summary>
    /// <returns>The other folder. It is empty.</returns>
    public string ReplaceTarget(bool byLink)
    {
        Directory.Move(Target, Path.Combine(Base, "moved"));
        string other = byLink ? Path.Combine(Base, "foreign") : Target;
        Directory.CreateDirectory(other);
        if (byLink)
            Directory.CreateSymbolicLink(Target, other);
        else
            Identity = "second";
        return other;
    }

    public void Dispose() => Directory.Delete(Base, recursive: true);

    private string CreateFolder(string path)
    {
        Directory.CreateDirectory(path);
        return Identity;
    }

    private bool IsOwn(string path, string identity) => identity == Identity && new DirectoryInfo(path).LinkTarget is null;

    private FileStream? CreateFile(string path, string identity, string name)
    {
        string file = Path.Combine(path, name);
        return IsOwn(path, identity) && !Path.Exists(file) ? new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None) : null;
    }

    private FileStream? ReadFile(string path, string identity, string name, FileShare share)
    {
        string file = Path.Combine(path, name);
        bool isFile = IsOwn(path, identity) && !Directory.Exists(file) && new FileInfo(file).LinkTarget is null;
        return isFile ? new FileStream(file, FileMode.Open, FileAccess.Read, share) : null;
    }

    private bool RemoveFolder(string path, string identity, Func<string, bool> isOwn)
    {
        if (!IsOwn(path, identity))
            return false;
        foreach (string file in Directory.GetFiles(path).Where(file => isOwn(Path.GetFileName(file))))
            File.Delete(file);
        Directory.Delete(path);
        return true;
    }
}

/// <summary>Time passes only while somebody waits. After each wait the test can change something.</summary>
internal sealed class WaitingClock(Action<int> afterWait) : TimeProvider
{
    private long now = 1;

    public int Waits { get; private set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => now;

    public long In(int waits) => now + waits * ResponseFile.Interval.Ticks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        now += dueTime.Ticks;
        Waits++;
        afterWait(Waits);
        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new PassedTimer();
    }

    private sealed class PassedTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => false;

        public void Dispose()
        {
            // Nothing is pending any more.
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
