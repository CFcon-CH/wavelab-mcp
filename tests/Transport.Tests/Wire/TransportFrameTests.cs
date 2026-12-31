using System.Buffers.Binary;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Tests.Wire;

public sealed class TransportFrameTests
{
    [Theory]
    [InlineData(0u)]
    [InlineData(BridgeProtocol.MaxMessageBytes + 1u)]
    [InlineData(uint.MaxValue)]
    public async Task InvalidDeclarationIsRejectedBeforeReadingPayload(uint length)
    {
        byte[] header = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(header, length);
        using var input = new HeaderOnlyStream(header);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await TransportFrame.ReadAsync(input, CancellationToken.None));
        Assert.Equal(sizeof(uint), input.Position);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0 })]
    [InlineData(new byte[] { 0, 0, 0, 2, 42 })]
    public async Task TruncatedFrameDoesNotBecomeACompleteMessage(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        await Assert.ThrowsAsync<EndOfStreamException>(async () =>
            await TransportFrame.ReadAsync(input, CancellationToken.None));
    }

    [Fact]
    public async Task ReadsOneFrameWithoutConsumingTheNext()
    {
        using var input = new MemoryStream([0, 0, 0, 1, 42, 0, 0, 0, 1, 43]);
        Assert.Equal(new byte[] { 42 }, await TransportFrame.ReadAsync(input, CancellationToken.None));
        Assert.Equal(new byte[] { 43 }, await TransportFrame.ReadAsync(input, CancellationToken.None));
    }

    [Fact]
    public async Task WritesMaxSizePayloadWithNetworkOrderLength()
    {
        using var output = new MemoryStream();
        byte[] payload = new byte[BridgeProtocol.MaxMessageBytes];
        payload[^1] = 42;
        await TransportFrame.WriteAsync(output, payload, CancellationToken.None);
        byte[] frame = output.ToArray();
        Assert.Equal<byte>([0, 1, 0, 0], frame[..sizeof(uint)]);
        Assert.Equal(payload, frame[sizeof(uint)..]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(BridgeProtocol.MaxMessageBytes + 1)]
    public async Task InvalidOutboundLengthWritesNothing(int length)
    {
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await TransportFrame.WriteAsync(output, new byte[length], CancellationToken.None));
        Assert.Equal(0, output.Length);
    }

    private sealed class HeaderOnlyStream(byte[] header) : MemoryStream(header)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position < sizeof(uint) && buffer.Length <= sizeof(uint)
                ? base.ReadAsync(buffer, cancellationToken)
                : throw new InvalidOperationException("Invalid frame attempted to read a payload.");
    }
}
