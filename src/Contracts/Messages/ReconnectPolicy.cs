using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Messages;

/// <summary>
/// One bounded series of connection attempts. The first attempt is immediate. A later series starts over with the
/// same values and only on request, there is no permanent polling. Orders are never sent again.
/// Start values, not measured.
/// </summary>
public static class ReconnectPolicy
{
    private static readonly TimeSpan[] Pauses =
        [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];

    public static int MaxAttempts => Pauses.Length + 1;

    /// <summary>Transport connection and check together, per attempt.</summary>
    public static TimeSpan AttemptLimit { get; } = TimeSpan.FromSeconds(3);

    public static TimeSpan MaxDuration => MaxAttempts * AttemptLimit + Pauses.Aggregate(TimeSpan.Zero, (sum, pause) => sum + pause);

    /// <summary>
    /// The pause before the next attempt, or null if the series ends. Only a failure from before the first order
    /// can be passed in, and only codes whose catalog row allows another attempt continue the series.
    /// </summary>
    public static TimeSpan? PauseAfter(int completedAttempts, ConnectionFailure last)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(completedAttempts);
        return completedAttempts < MaxAttempts && ErrorCatalog.Get(last.Code).Next == NextStep.NewConnectionAttempt
            ? Pauses[completedAttempts - 1]
            : null;
    }
}
