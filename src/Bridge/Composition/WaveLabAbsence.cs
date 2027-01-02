namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>
/// Finds the end of WaveLab without a process proof: two complete process lists without any WaveLab program, at least
/// <see cref="Gap"/> apart. Every other list starts anew. It looks at names only and never ties a number to a process.
/// A very late start by Windows after the second list is not fully excluded; the check before every new start catches it,
/// because it refuses while WaveLab runs.
/// </summary>
/// <param name="countWaveLab">Running WaveLab programs, its helper included. Null: the list is not complete.</param>
internal sealed class WaveLabAbsence(Func<int?> countWaveLab, TimeProvider clock)
{
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);
    private long? emptySince;
    private int? count;

    /// <summary>Reads the list once. True as soon as the absence is established.</summary>
    public bool Look()
    {
        long now = clock.GetTimestamp();
        count = countWaveLab();
        if (count != 0)
        {
            emptySince = null;
            return false;
        }
        if (emptySince is { } since)
            return clock.GetElapsedTime(since, now) >= Gap;
        emptySince = clock.GetTimestamp();
        return false;
    }

    /// <summary>Zero only for an established absence, otherwise the first list that speaks against it. Takes about ten seconds.</summary>
    public async Task<int?> CountAsync()
    {
        while (!Look() && count == 0)
            await Task.Delay(Pause, clock).ConfigureAwait(false);
        return count;
    }
}
