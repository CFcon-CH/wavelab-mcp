using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Client;

namespace WaveLab.Mcp.Adapter.Host;

/// <summary>Either a report from the admitted bridge or the reason why there is none.</summary>
/// <param name="Age">Time since the failure was found. Zero with a report.</param>
/// <param name="Retrying">The current series of attempts has not ended.</param>
internal sealed record Exchange<T>(T? Report, ConnectionFailure? Failure, TimeSpan Age, bool Retrying) where T : class;

/// <summary>
/// The connection of this adapter to the bridge. One bounded series of attempts runs at the start, one after each loss of an
/// admitted connection and one when a call finds neither a connection nor a running series. Without calls there are no more.
/// Each measurement has a short connection of its own.
/// </summary>
internal sealed class BridgeLink : IAsyncDisposable
{
    // Start value. Leaves one second of the answer's deadline for sending it.
    private static readonly TimeSpan AskLimit = DeadlineTable.Get(DeadlineKind.StatusAnswer).Limit - TimeSpan.FromSeconds(1);

    // Start value. Counts from the call, so an exchange on the new connection keeps two seconds.
    private static readonly TimeSpan SeriesWait = TimeSpan.FromSeconds(2);

    private readonly Func<CancellationToken, Task<(ClientConnection?, ConnectionFailure?)>> connect;
    private readonly TimeProvider clock;
    private readonly ErrorLog log;
    private readonly ConnectionAttempts attempts;
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource found = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock starting = new();
    // One exchange at a time, as on the connection itself. So the last report is also the last one that is remembered.
    private readonly SemaphoreSlim turn = new(1);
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

    /// <summary>
    /// The releases may have changed. Only while somebody listens, the adapter asks for them: once after each admission and
    /// with each <see cref="RefreshAsync"/>. There is no polling.
    /// </summary>
    public event Action? ReleasesChanged;

    /// <summary>What the bridge has released on the current connection as far as known. Empty without a connection.</summary>
    public IReadOnlyList<CapabilityName> Released => Volatile.Read(ref current).Released;

    /// <summary>Starts another series in the background if there is no connection and the last series has ended.</summary>
    public void Renew()
    {
        using Lock.Scope alone = starting.EnterScope();
        // In this order: a series stores its connection before it ends.
        if (Volatile.Read(ref series).IsCompleted && Volatile.Read(ref current).Connection is null)
            Volatile.Write(ref series, RunSeriesAsync(Task.CompletedTask));
    }

    /// <summary>Reads the releases again if there is a connection. Without one it starts a series like a call, but never waits for it.</summary>
    public Task RefreshAsync()
    {
        Renew();
        return ReadReleasesAsync(renew: true);
    }

    public Task<Exchange<DiagnosticsReport>> DiagnoseAsync() => AskAsync(RequestReportAsync);

    /// <summary>
    /// Asks once and answers within the deadline, with or without a bridge. Without one it waits briefly for the renewed
    /// series. If that finds none in time, the answer is the last finding. A client that gives up does not end the exchange,
    /// because that would cost the connection.
    /// </summary>
    public async Task<Exchange<T>> AskAsync<T>(Func<ClientConnection, CancellationToken, Task<(T?, ConnectionFailure?)>> ask) where T : class
    {
        using var patience = new CancellationTokenSource(SeriesWait, clock);
        using var limit = new CancellationTokenSource(AskLimit, clock);
        try
        {
            await found.Task.WaitAsync(limit.Token).ConfigureAwait(false);
            if (Volatile.Read(ref current).Connection is null)
            {
                Renew();
                // It stores a connection before it ends, and ends with the first one.
                await Volatile.Read(ref series).WaitAsync(patience.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            Finding used = Volatile.Read(ref current);
            return used.Connection is null
                ? new Exchange<T>(null, used.Failure, clock.GetElapsedTime(used.Stamp), !Volatile.Read(ref series).IsCompleted)
                : await ExchangeAsync(used, ask, true, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new Exchange<T>(null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.SilentUntilDeadline), TimeSpan.Zero,
                !Volatile.Read(ref series).IsCompleted);
        }
    }

    /// <summary>
    /// Measures over a connection of its own, because a connection carries only one exchange at a time and status and diagnosis
    /// must not wait for it. There is one attempt to connect, and the request is sent at most once. The connection ends with the
    /// call, so a call that is given up ends the measurement in the bridge as well.
    /// </summary>
    public async Task<MeasurementAnswer> MeasureAsync(string path, CancellationToken cancellationToken)
    {
        var request = new MeasurementRequest(Guid.NewGuid(), path);
        using var patience = new CancellationTokenSource(ReconnectPolicy.AttemptLimit, clock);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(patience.Token, cancellationToken);
        try
        {
            (ClientConnection? connection, ConnectionFailure? failure) = await ConnectAsync(attempt.Token).ConfigureAwait(false);
            if (failure is not null)
                return new MeasurementFailed(request.CorrelationId, new MeasurementFailure(failure.Code, null));
            using (connection)
                return await connection!.SendMeasurementAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Given up before anything was sent.
            return ConnectionErrors.AfterMeasurementSend(request.CorrelationId, null);
        }
    }

    /// <summary>Ends one second before the deadline of the answer, which is left for sending it.</summary>
    public CancellationTokenSource LimitAnswer(DeadlineKind kind) => new(DeadlineTable.Get(kind).Limit - TimeSpan.FromSeconds(1), clock);

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        await series.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        // The turn stays usable, because an exchange may still run and gives it back.
        current.Connection?.Dispose();
        stop.Dispose();
    }

    private static Task<(DiagnosticsReport?, ConnectionFailure?)> RequestReportAsync(ClientConnection connection, CancellationToken cancellationToken) =>
        connection.RequestDiagnosticsAsync(new DiagnosticsRequest(Guid.NewGuid()), cancellationToken);

    /// <param name="renew">Whether a loss starts a series.</param>
    private async Task<Exchange<T>> ExchangeAsync<T>(Finding used, Func<ClientConnection, CancellationToken, Task<(T?, ConnectionFailure?)>> ask,
        bool renew, CancellationToken cancellationToken) where T : class
    {
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (T? report, ConnectionFailure? failure) = await ask(used.Connection!, cancellationToken).ConfigureAwait(false);
            if (failure is not null)
                Replace(used, failure, renew);
            else if (report is DiagnosticsReport { Capabilities: var findings })
                Volatile.Write(ref current, used with { Released = [.. findings.Where(finding => finding.Released).Select(finding => finding.Name)] });
            ReleasesChanged?.Invoke();
            return new Exchange<T>(report, failure, TimeSpan.Zero, failure is not null);
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>A connection that stays busy until the deadline proves neither a loss nor a withdrawal, so the last report stays.</summary>
    private async Task ReadReleasesAsync(bool renew)
    {
        Finding used = Volatile.Read(ref current);
        if (ReleasesChanged is null || used.Connection is null)
            return;
        using var limit = new CancellationTokenSource(AskLimit, clock);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, stop.Token);
        try
        {
            await ExchangeAsync(used, RequestReportAsync, renew, either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // See above.
        }
    }

    /// <summary>Several calls may notice the same loss. Only the first one starts a series. The end of the adapter is no loss.</summary>
    private void Replace(Finding lost, ConnectionFailure failure, bool renew)
    {
        using Lock.Scope alone = starting.EnterScope();
        if (stop.IsCancellationRequested || !ReferenceEquals(Volatile.Read(ref current).Connection, lost.Connection))
            return;
        Volatile.Write(ref current, new Finding(null, failure, clock.GetTimestamp()));
        log.Write(Describe(failure));
        if (!renew)
            return;
        Volatile.Write(ref series, RunSeriesAsync(series));
    }

    private async Task RunSeriesAsync(Task previous)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        await attempts.RunAsync(TryAsync, stop.Token).ConfigureAwait(false);
        // A bridge that admits and then fails must not cause attempts without end.
        await ReadReleasesAsync(renew: false).ConfigureAwait(false);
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

    private sealed record Finding(ClientConnection? Connection, ConnectionFailure? Failure, long Stamp)
    {
        public IReadOnlyList<CapabilityName> Released { get; init; } = [];
    }
}
