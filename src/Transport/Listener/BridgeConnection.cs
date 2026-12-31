using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Listener;

/// <summary>Both are called exactly once per admitted connection.</summary>
/// <param name="Began">Before its first message is read.</param>
/// <param name="Ended">Also while a request of this connection waits or runs. That request is not aborted by it.</param>
public sealed record ConnectionReports(Action<Guid> Began, Action<Guid> Ended);

public static class BridgeConnection
{
    // Start value, not measured. Counts from the stop of the bridge, or from the start of a later answer.
    private static readonly TimeSpan LastAnswerLimit = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Processes strictly typed application messages on an already admitted connection, one at a time. It keeps reading while
    /// a request is dispatched: the client sends nothing before its answer, so whatever arrives then ends the connection.
    /// When the bridge stops, the answer to a dispatched request is still sent. Without it the client must assume an unknown outcome.
    /// </summary>
    public static async Task ServeAsync(Stream stream, Guid connection,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports reports,
        CancellationToken cancellationToken)
    {
        Task unanswered = Task.CompletedTask;
        reports.Began(connection);
        try
        {
            Task<BridgeMessage?> next = ReadAsync(stream, cancellationToken);
            while (await next.ConfigureAwait(false) is { } message and (StatusRequest or DiagnosticsRequest or OrderRequest))
            {
                Task<BridgeMessage> reply = dispatch(connection, message, cancellationToken).AsTask();
                next = ReadAsync(stream, cancellationToken);
                if (await Task.WhenAny(reply, (Task)next).ConfigureAwait(false) == next && !cancellationToken.IsCancellationRequested)
                {
                    unanswered = reply;
                    break;
                }
                await AnswerAsync(stream, await reply.ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            reports.Ended(connection);
        }
        await unanswered.ConfigureAwait(false);
    }

    private static async Task AnswerAsync(Stream stream, BridgeMessage reply, CancellationToken stop)
    {
        using var limit = new CancellationTokenSource();
        using var stopping = stop.Register(() => limit.CancelAfter(LastAnswerLimit));
        await TransportHandshake.WriteMessageAsync(stream, reply, limit.Token).ConfigureAwait(false);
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
