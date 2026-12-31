using System.Buffers.Binary;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Transport.Wire;

/// <summary>A four-byte big-endian length followed by a bounded, non-empty payload.</summary>
public static class TransportFrame
{
    private const string InvalidLength = "Invalid bridge frame length.";

    public static async ValueTask<byte[]> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[sizeof(uint)];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
        ValidateLength(length);
        byte[] payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return payload;
    }

    public static async ValueTask WriteAsync(Stream stream, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        uint length = (uint)payload.Length;
        ValidateLength(length);
        byte[] header = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(header, length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateLength(uint length)
    {
        if (length == 0 || length > BridgeProtocol.MaxMessageBytes)
            throw new InvalidDataException(InvalidLength);
    }
}
