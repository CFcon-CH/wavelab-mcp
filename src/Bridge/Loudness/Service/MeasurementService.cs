using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Loudness.Wav;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Loudness.Service;

/// <summary>
/// Measures one file at a time, apart from the order queue and the journal. A file access that hangs keeps only this one place
/// occupied. The caller still gets its answer in time.
/// </summary>
public sealed class MeasurementService(IAudioFileAccess files, IMeasurementSwitch control, TimeProvider clock)
{
    private static readonly TimeSpan Limit = DeadlineTable.Get(DeadlineKind.MeasurementInBridge).Limit;
    private bool occupied;

    /// <summary>Whether a folder is chosen. Says nothing about a running measurement.</summary>
    public bool IsOn => !control.Selection.IsCancellationRequested;

    /// <exception cref="OperationCanceledException">The bridge stops. There is no answer any more.</exception>
    public async Task<MeasurementAnswer> MeasureAsync(MeasurementRequest request, CancellationToken stopping)
    {
        CancellationToken selection = control.Selection;
        if (selection.IsCancellationRequested)
            return Failed(request, ErrorCode.MeasurementOff);
        if (Interlocked.Exchange(ref occupied, true))
            return Failed(request, ErrorCode.MeasurementBusy);

        using var deadline = new CancellationTokenSource(Limit, clock);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(selection, stopping, deadline.Token);
        CancellationToken ended = end.Token;
        // An own thread: a file access can hang for good and must not take one from the pool.
        Task<MeasurementAnswer> work = Task.Factory.StartNew(() => Measure(request, ended), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await ((Task)work).WaitAsync(ended).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Checked after the work as well: a result for a folder that is no longer chosen is dropped.
        stopping.ThrowIfCancellationRequested();
        if (selection.IsCancellationRequested)
            return Failed(request, ErrorCode.MeasurementOff);
        if (deadline.IsCancellationRequested)
            return Failed(request, ErrorCode.MeasurementTimeout);
        return await work.ConfigureAwait(false);
    }

    private MeasurementAnswer Measure(MeasurementRequest request, CancellationToken ended)
    {
        try
        {
            AudioFileOpening opening = files.Open(request.Path, ended);
            if (opening.File is not { } file)
                return new MeasurementFailed(request.CorrelationId, opening.Failure!);
            using (file)
                return new MeasurementCompleted(request.CorrelationId, MeasurementResults.Describe(LoudnessMeter.Measure(file, ended)));
        }
        catch (WaveFailure failure)
        {
            return new MeasurementFailed(request.CorrelationId, MeasurementResults.Describe(failure));
        }
        catch (AudioFileReadException failure)
        {
            return new MeasurementFailed(request.CorrelationId, failure.Failure);
        }
        finally
        {
            Volatile.Write(ref occupied, false);
        }
    }

    private static MeasurementFailed Failed(MeasurementRequest request, ErrorCode code) =>
        new(request.CorrelationId, new MeasurementFailure(code, null));
}
