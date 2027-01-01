namespace WaveLab.Mcp.Windows.Tests.ComHost;

internal sealed class ManualTimeProvider : TimeProvider
{
    private long ticks;
    private ManualTimer? timer;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref ticks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Assert.Equal(Timeout.InfiniteTimeSpan, period);
        var next = new ManualTimer(callback, state, GetTimestamp() + dueTime.Ticks);
        Volatile.Write(ref timer, next);
        return next;
    }

    public void Advance(TimeSpan elapsed, bool fire = true)
    {
        long now = Interlocked.Add(ref ticks, elapsed.Ticks);
        if (fire)
            Volatile.Read(ref timer)?.Fire(now);
    }

    private sealed class ManualTimer(TimerCallback callback, object? state, long deadline) : ITimer
    {
        private int active = 1;

        public void Fire(long now)
        {
            if (now >= deadline && Interlocked.Exchange(ref active, 0) == 1)
                callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => Interlocked.Exchange(ref active, 0);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
