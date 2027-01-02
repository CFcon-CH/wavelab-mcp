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

    /// <summary>True while the stand-in for the system holds the folder.</summary>
    public bool IsHeld { get; private set; }

    public ErrorCode? TryCreate(out CarrierWorkspace? workspace, Func<string, HeldFolder?>? create = null) =>
        CarrierWorkspace.Create(Root, RequestId, create ?? Hold, out workspace);

    public CarrierWorkspace Create()
    {
        Assert.Null(TryCreate(out var workspace));
        return workspace!;
    }

    public HeldFolder Hold(string path)
    {
        Directory.CreateDirectory(path);
        IsHeld = true;
        return new HeldFolder(name => CreateFile(Path.Combine(path, name)), (name, share) => ReadFile(Path.Combine(path, name), share),
            isOwn => RemoveFolder(path, isOwn), () => IsHeld = false);
    }

    public void Dispose() => Directory.Delete(Base, recursive: true);

    private static FileStream? CreateFile(string file) =>
        Path.Exists(file) ? null : new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);

    private static FileStream? ReadFile(string file, FileShare share) =>
        Directory.Exists(file) || new FileInfo(file).LinkTarget is not null ? null : new FileStream(file, FileMode.Open, FileAccess.Read, share);

    private bool RemoveFolder(string path, Func<string, bool> isOwn)
    {
        IsHeld = false;
        if (new DirectoryInfo(path).LinkTarget is not null)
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
