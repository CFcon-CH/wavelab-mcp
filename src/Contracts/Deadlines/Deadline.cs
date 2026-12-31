namespace WaveLab.Mcp.Contracts.Deadlines;

/// <summary>
/// Starts when created and uses the monotonic clock, so a changed system time has no influence.
/// An expired deadline ends an answer. It never stops a platform call that is already running.
/// </summary>
public sealed class Deadline(DeadlineKind kind, TimeProvider clock)
{
    private readonly long startedAt = clock.GetTimestamp();

    public DeadlineKind Kind => kind;

    /// <summary>True as soon as now is equal to or later than the end.</summary>
    public bool IsExpired => clock.GetElapsedTime(startedAt) >= DeadlineTable.Get(kind).Limit;
}
