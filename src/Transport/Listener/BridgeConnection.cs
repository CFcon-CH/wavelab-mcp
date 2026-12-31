using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Listener;

public static class BridgeConnection
{
    /// <summary>Processes strictly typed application messages on an already admitted connection.</summary>
    public static async Task ServeAsync(Stream stream, Guid connection,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, CancellationToken cancellationToken)
    {
        while (true)
        {
            BridgeMessage? message;
            try
            {
                message = (await TransportHandshake.ReadMessageAsync(stream, cancellationToken).ConfigureAwait(false)).Message;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                return;
            }
            if (message is not (StatusRequest or DiagnosticsRequest or OrderRequest))
                return;
            BridgeMessage reply = await dispatch(connection, message, cancellationToken).ConfigureAwait(false);
            await TransportHandshake.WriteMessageAsync(stream, reply, cancellationToken).ConfigureAwait(false);
        }
    }
}
