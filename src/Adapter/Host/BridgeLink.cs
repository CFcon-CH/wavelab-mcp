using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Transport.Client;

namespace WaveLab.Mcp.Adapter.Host;

/// <summary>Either a report from the admitted bridge or the reason why there is none.</summary>
/// <param name="Age">Time since the failure was found. Zero with a report.</param>
/// <param name="Retrying">The current series of attempts has not ended.</param>
internal sealed record Exchange<T>(T? Report, ConnectionFailure? Failure, TimeSpan Age, bool Retrying) where T : class;

/// <summary>
/// The connection of this adapter to the bridge. One bounded series of attempts runs at the start, one after each loss of an
/// admitted connection and one when a call finds neither a connection nor a running series. Without calls there are no more.
/// </summary>
internal sealed class BridgeLink : IAsyncDisposable
{
    // Start value. Leaves one second of the answer's deadline for sending it.
    private static readonly TimeSpan AskLimit = DeadlineTable.Get(DeadlineKind.StatusAnswer).Limit - TimeSpan.FromSeconds(1);

    private readonly Func<CancellationToken, Task<(ClientConnection?, ConnectionFailure?)>> connect;
    private readonly TimeProvider clock;
    private readonly ErrorLog log;
    private readonly ConnectionAttempts attempts;
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource found = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock starting = new();
    private Finding current;
    private Task series;

    /// <summary>Starts the first series in the background.</summary>
    public BridgeLink(Func<CancellationToken, Task<(ClientConnection?, ConnectionFailure?)>> connect, TimeProvider clock, ErrorLog log)
    {
        this.connect = connect;
        this.clock = clock;
        this.log = log;
        attempts = new ConnectionAttempts(clock);
        current = new Finding(null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.SilentUntilDeadline), clock.GetTimestamp());
        series = RunSeriesAsync(Task.CompletedTask);
    }

    /// <summary>Starts another series in the background if there is no connection and the last series has ended.</summary>
    public void Renew()
    {
        lock (starting)
        {
            // In this order: a series stores its connection before it ends.
            if (Volatile.Read(ref series).IsCompleted && Volatile.Read(ref current).Connection is null)
                Volatile.Write(ref series, RunSeriesAsync(Task.CompletedTask));
        }
    }

    /// <summary>
    /// Asks once and answers within the deadline, with or without a bridge. Without one the answer is the last finding, and
    /// only a later call sees what the renewed series finds. A client that gives up does not end the exchange, because that
    /// would cost the connection.
    /// </summary>
    public async Task<Exchange<T>> AskAsync<T>(Func<ClientConnection, CancellationToken, Task<(T?, ConnectionFailure?)>> ask) where T : class
    {
        using var limit = new CancellationTokenSource(AskLimit, clock);
        try
        {
            await found.Task.WaitAsync(limit.Token).ConfigureAwait(false);
            Finding used = Volatile.Read(ref current);
            if (used.Connection is null)
            {
                Renew();
                return new Exchange<T>(null, used.Failure, clock.GetElapsedTime(used.Stamp), true);
            }
            (T? report, ConnectionFailure? failure) = await ask(used.Connection, limit.Token).ConfigureAwait(false);
            if (failure is null)
                return new Exchange<T>(report, null, TimeSpan.Zero, false);
            Replace(used, failure);
            return new Exchange<T>(null, failure, TimeSpan.Zero, true);
        }
        catch (OperationCanceledException)
        {
            return new Exchange<T>(null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.SilentUntilDeadline), TimeSpan.Zero,
                !Volatile.Read(ref series).IsCompleted);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        await series.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        current.Connection?.Dispose();
        stop.Dispose();
    }

    /// <summary>Several calls may notice the same loss. Only the first one starts a series.</summary>
    private void Replace(Finding lost, ConnectionFailure failure)
    {
        lock (starting)
        {
            if (!ReferenceEquals(Volatile.Read(ref current), lost))
                return;
            Volatile.Write(ref current, new Finding(null, failure, clock.GetTimestamp()));
            log.Write(Describe(failure));
            Volatile.Write(ref series, RunSeriesAsync(series));
        }
    }

    private async Task RunSeriesAsync(Task previous)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        await attempts.RunAsync(TryAsync, stop.Token).ConfigureAwait(false);
    }

    private async Task<(ClientConnection?, ConnectionFailure?)> TryAsync(CancellationToken cancellationToken)
    {
        (ClientConnection? connection, ConnectionFailure? failure) = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref current, new Finding(connection, failure, clock.GetTimestamp()));
        found.TrySetResult();
        log.Write(failure is null ? "connected" : Describe(failure));
        return (connection, failure);
    }

    private async Task<(ClientConnection?, ConnectionFailure?)> ConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await connect(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return (null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.SilentUntilDeadline));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Without this a surprise would end the series silently. Its message may name a path.
            log.Write($"unexpected {error.GetType().Name}");
            return (null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly));
        }
    }

    private static string Describe(ConnectionFailure failure) => $"{ErrorCatalog.Get(failure.Code).WireName} ({failure.Reason})";

    private sealed record Finding(ClientConnection? Connection, ConnectionFailure? Failure, long Stamp);
}
