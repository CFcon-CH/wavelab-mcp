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

    public ErrorCode? TryCreate(out CarrierWorkspace? workspace, Action<string>? create = null) =>
        CarrierWorkspace.Create(Root, RequestId, create ?? (path => Directory.CreateDirectory(path)), out workspace);

    public CarrierWorkspace Create()
    {
        Assert.Null(TryCreate(out var workspace));
        return workspace!;
    }

    public void Dispose() => Directory.Delete(Base, recursive: true);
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
