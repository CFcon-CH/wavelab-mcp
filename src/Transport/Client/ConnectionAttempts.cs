using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Transport.Client;

/// <summary>Owns one explicitly requested connection series at a time; never receives or retries an order.</summary>
public sealed class ConnectionAttempts(TimeProvider clock, Func<TimeSpan, CancellationToken, Task> delay)
{
    private int running;

    public ConnectionAttempts(TimeProvider clock) : this(clock, (pause, token) => Task.Delay(pause, clock, token)) { }

    /// <summary>Null means an already running series has taken the slot. Nothing is queued.</summary>
    public async Task<(T? Connection, ConnectionFailure? Failure)?> RunAsync<T>(
        Func<CancellationToken, Task<(T?, ConnectionFailure?)>> connect, CancellationToken cancellationToken) where T : class
    {
        if (Interlocked.CompareExchange(ref running, 1, 0) != 0)
            return null;

        try
        {
            for (int count = 1; ; count++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (T? connection, ConnectionFailure? failure) = await AttemptAsync(connect, cancellationToken).ConfigureAwait(false);
                if (failure is null)
                    return (connection, null);
                if (ReconnectPolicy.PauseAfter(count, failure) is not { } pause)
                    return (null, failure);
                await delay(pause, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref running, 0);
        }
    }

    private async Task<(T?, ConnectionFailure?)> AttemptAsync<T>(
        Func<CancellationToken, Task<(T?, ConnectionFailure?)>> connect, CancellationToken cancellationToken) where T : class
    {
        using var deadline = new CancellationTokenSource(ReconnectPolicy.AttemptLimit, clock);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            return await connect(attempt.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            return (null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.SilentUntilDeadline));
        }
    }
}
