using System.Diagnostics;
using System.Runtime.Versioning;

namespace WaveLab.Mcp.S3Probe;

internal sealed class ProbeDeadline(TimeSpan limit)
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private static readonly ProbeReport Expired = new("deadline_outcome_unknown");

    public TimeSpan Remaining => limit - clock.Elapsed;

    public void RequireTime()
    {
        if (Remaining <= TimeSpan.Zero)
            throw new TimeoutException();
    }

    [SupportedOSPlatform("windows")]
    public static ProbeReport RunBounded(ProbeDeadline deadline, Func<ProbeReport> run, bool sta = true)
    {
        var completion = new TaskCompletionSource<ProbeReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                deadline.RequireTime();
                completion.SetResult(run());
            }
            catch (TimeoutException)
            {
                completion.SetResult(Expired);
            }
            catch (Exception error)
            {
                completion.SetResult(new("operation_failed", HResult: error.HResult));
            }
        }) { IsBackground = true };
        if (sta)
            worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        var wait = deadline.Remaining;
        if (wait <= TimeSpan.Zero)
            return Expired;
        try
        {
            return completion.Task.WaitAsync(wait).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            // No thread termination, looping back, or second activation. The console can exit normally.
            return Expired;
        }
    }
}
