namespace WaveLab.Mcp.Windows.Tests.ComHost;

internal sealed class ManualTimeProvider : TimeProvider
{
    private long ticks;
    private ManualTimer? timer;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public TimeSpan TickPerRead { get; init; }

    public override long GetTimestamp() => Interlocked.Add(ref ticks, TickPerRead.Ticks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Assert.Equal(Timeout.InfiniteTimeSpan, period);
        var next = new ManualTimer(callback, state, Interlocked.Read(ref ticks) + dueTime.Ticks);
        Volatile.Write(ref timer, next);
        return next;
    }

    public void Advance(TimeSpan elapsed, bool fire = true)
    {
        long now = Interlocked.Add(ref ticks, elapsed.Ticks);
        if (fire)
            Volatile.Read(ref timer)?.Fire(now);
    }

    // ITimer.Dispose cannot retract a callback that has already been queued.
    public void DeliverQueuedCallback() => Volatile.Read(ref timer)!.Deliver();

    private sealed class ManualTimer(TimerCallback callback, object? state, long deadline) : ITimer
    {
        private int active = 1;

        public void Fire(long now)
        {
            if (now >= deadline && Interlocked.Exchange(ref active, 0) == 1)
                Deliver();
        }

        public void Deliver() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => Interlocked.Exchange(ref active, 0);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
