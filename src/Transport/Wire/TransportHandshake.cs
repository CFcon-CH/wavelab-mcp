using System.Security.Cryptography;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Wire;

/// <summary>The application handshake on an already authenticated, allowed TLS stream.</summary>
public static class TransportHandshake
{
    private static readonly byte[] Rejected = [0];
    private static readonly byte[] Accepted = [1];

    public static async Task<Guid?> AcceptAsync(Stream tls, TicketStore tickets, CancellationToken cancellationToken)
    {
        bool admitted = await RedeemAsync(tls, tickets, cancellationToken).ConfigureAwait(false);
        await tls.WriteAsync(admitted ? Accepted : Rejected, cancellationToken).ConfigureAwait(false);
        if (!admitted)
            return null;

        DecodeResult request = await ReadMessageAsync(tls, cancellationToken).ConfigureAwait(false);
        if (request.Message is not Hello)
        {
            var code = request.Failure == DecodeFailure.VersionMismatch ? ErrorCode.ProtocolMismatch : ErrorCode.Disconnected;
            await WriteMessageAsync(tls, new Refused(code), cancellationToken).ConfigureAwait(false);
            return null;
        }

        Guid id = Guid.NewGuid();
        await WriteMessageAsync(tls, new Hello(), cancellationToken).ConfigureAwait(false);
        await tls.WriteAsync(id.ToByteArray(bigEndian: true), cancellationToken).ConfigureAwait(false);
        return id;
    }

    public static async Task<(Guid?, ConnectionFinding?)> JoinAsync(Stream tls, byte[] ticket, CancellationToken cancellationToken)
    {
        await tls.WriteAsync(ticket, cancellationToken).ConfigureAwait(false);
        byte[] admission = new byte[1];
        await tls.ReadExactlyAsync(admission, cancellationToken).ConfigureAwait(false);
        if (admission[0] != 1)
            return (null, admission[0] == 0 ? ConnectionFinding.CredentialRejected : ConnectionFinding.InvalidReply);

        await WriteMessageAsync(tls, new Hello(), cancellationToken).ConfigureAwait(false);
        DecodeResult reply = await ReadMessageAsync(tls, cancellationToken).ConfigureAwait(false);
        if (reply.Failure == DecodeFailure.VersionMismatch || reply.Message is Refused { Code: ErrorCode.ProtocolMismatch })
            return (null, ConnectionFinding.VersionMismatch);
        if (reply.Message is not Hello)
            return (null, ConnectionFinding.InvalidReply);

        byte[] idBytes = new byte[16];
        await tls.ReadExactlyAsync(idBytes, cancellationToken).ConfigureAwait(false);
        Guid id = new(idBytes, bigEndian: true);
        return id == Guid.Empty ? (null, ConnectionFinding.InvalidReply) : (id, null);
    }

    private static async Task<bool> RedeemAsync(Stream stream, TicketStore tickets, CancellationToken cancellationToken)
    {
        byte[] supplied = new byte[TicketStore.TicketBytes];
        try
        {
            await stream.ReadExactlyAsync(supplied, cancellationToken).ConfigureAwait(false);
            return tickets.Consume(supplied);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(supplied);
        }
    }

    internal static async ValueTask<DecodeResult> ReadMessageAsync(Stream stream, CancellationToken cancellationToken) =>
        BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(stream, cancellationToken).ConfigureAwait(false));

    internal static ValueTask WriteMessageAsync(Stream stream, BridgeMessage message, CancellationToken cancellationToken)
    {
        // On an out-of-bounds serialization the codec returns an empty payload; framing refuses it before writing.
        _ = BridgeMessageCodec.TryEncode(message, out byte[] payload);
        return TransportFrame.WriteAsync(stream, payload, cancellationToken);
    }
}
