using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Listener;

/// <summary>Both are called exactly once per admitted connection.</summary>
/// <param name="Began">Before its first message is read.</param>
/// <param name="Ended">Also while a request of this connection waits or runs. That request is not aborted by it.</param>
public sealed record ConnectionReports(Action<Guid> Began, Action<Guid> Ended);

public static class BridgeConnection
{
    // Start value, not measured. Counts from the stop of the bridge and covers waiting for the answer and writing it.
    private static readonly TimeSpan LastAnswerLimit = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Processes strictly typed application messages on an already admitted connection, one at a time. It keeps reading while
    /// a request is dispatched: the client sends nothing before its answer, so whatever arrives then ends the connection.
    /// When the bridge stops, the answer to a dispatched request is still sent if it is ready in time. Without it the client must
    /// assume an unknown outcome. A request that takes longer is left running, not aborted.
    /// </summary>
    public static async Task ServeAsync(Stream stream, Guid connection,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports reports,
        CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource();
        using var stopping = cancellationToken.Register(() => limit.CancelAfter(LastAnswerLimit));
        Task unanswered = Task.CompletedTask;
        reports.Began(connection);
        try
        {
            Task<BridgeMessage?> next = ReadAsync(stream, cancellationToken);
            while (await next.ConfigureAwait(false) is { } message and (StatusRequest or DiagnosticsRequest or OrderRequest or MeasurementRequest))
            {
                Task<BridgeMessage> reply = dispatch(connection, message, cancellationToken).AsTask();
                // Nobody awaits an abandoned request any more, its late failure still counts as observed.
                _ = reply.ContinueWith(static late => late.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                next = ReadAsync(stream, cancellationToken);
                bool readFirst = await Task.WhenAny(reply, (Task)next).ConfigureAwait(false) == next;
                if ((readFirst && !cancellationToken.IsCancellationRequested)
                    || (next.IsCompletedSuccessfully && await next.ConfigureAwait(false) is not null))
                {
                    unanswered = reply;
                    break;
                }
                BridgeMessage answer = await reply.WaitAsync(limit.Token).ConfigureAwait(false);
                await TransportHandshake.WriteMessageAsync(stream, answer, limit.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            reports.Ended(connection);
        }
        await unanswered.WaitAsync(limit.Token).ConfigureAwait(false);
    }

    /// <summary>Null when the stream has ended or carries no valid message.</summary>
    private static async Task<BridgeMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            return (await TransportHandshake.ReadMessageAsync(stream, cancellationToken).ConfigureAwait(false)).Message;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return null;
        }
    }
}
