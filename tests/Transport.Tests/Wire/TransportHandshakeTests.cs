using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.TestDoubles.Fakes;
using WaveLab.Mcp.Transport.Identity;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Tests.Wire;

public sealed class TransportHandshakeTests
{
    [Fact]
    public async Task AcceptedTicketAndVersionReceiveFreshConnectionIdentifiers()
    {
        using var tickets = new TicketStore(new ManualClock());
        Guid first = await ConnectAsync(tickets);
        Guid second = await ConnectAsync(tickets);
        Assert.NotEqual(first, second);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong")]
    [InlineData("expired")]
    [InlineData("replayed")]
    public async Task UnqualifiedTicketsNeverReachTheVersionExchange(string scenario)
    {
        var clock = new ManualClock();
        using var tickets = new TicketStore(clock);
        for (int i = 0; i < 10; i++)
        {
            byte[] ticket = Assert.IsType<byte[]>(tickets.Issue());
            switch (scenario)
            {
                case "missing":
                    using (var empty = new Transcript([]))
                    {
                        await Assert.ThrowsAsync<EndOfStreamException>(() => AcceptAsync(empty, tickets));
                        Assert.Empty(empty.Written);
                    }
                    continue;
                case "wrong":
                    ticket[0] ^= 1;
                    break;
                case "expired":
                    clock.Advance(ReconnectPolicy.AttemptLimit);
                    break;
                default:
                    Assert.True(tickets.Consume(ticket));
                    break;
            }
            using var stream = new Transcript(ticket);
            Assert.Null(await AcceptAsync(stream, tickets));
            Assert.Equal(ticket.Length, stream.BytesRead);
            Assert.Equal(new byte[] { 0 }, stream.Written);
        }
    }

    [Theory]
    [InlineData("{\"type\":\"hello\",\"protocol_version\":0}", ErrorCode.ProtocolMismatch)]
    [InlineData("{\"type\":\"hello\",\"protocol_version\":1}", ErrorCode.ProtocolMismatch)]
    [InlineData("{\"type\":\"unknown\",\"protocol_version\":2}", ErrorCode.Disconnected)]
    public async Task BadVersionOrUnknownMessageNeverProducesAConnection(string input, ErrorCode code)
    {
        using var tickets = new TicketStore(new ManualClock());
        byte[] ticket = Assert.IsType<byte[]>(tickets.Issue());
        using var incoming = new MemoryStream();
        await incoming.WriteAsync(ticket);
        await TransportFrame.WriteAsync(incoming, System.Text.Encoding.UTF8.GetBytes(input), CancellationToken.None);
        using var stream = new Transcript(incoming.ToArray());
        Assert.Null(await AcceptAsync(stream, tickets));
        Assert.False(tickets.Consume(ticket));
        using var output = new MemoryStream(stream.Written);
        Assert.Equal(1, output.ReadByte());
        var refusal = Assert.IsType<Refused>(BridgeMessageCodec.Decode(
            await TransportFrame.ReadAsync(output, CancellationToken.None)).Message);
        Assert.Equal(code, refusal.Code);
    }

    [Theory]
    [InlineData(0, ErrorCode.ClientNotAuthorized, ConnectionFinding.CredentialRejected)]
    [InlineData(2, ErrorCode.ClientNotAuthorized, ConnectionFinding.InvalidReply)]
    [InlineData(1, ErrorCode.ProtocolMismatch, ConnectionFinding.VersionMismatch)]
    [InlineData(1, ErrorCode.Disconnected, ConnectionFinding.InvalidReply)]
    public async Task ClientDoesNotEnterConnectedStateOnFailedHandshake(int admission, ErrorCode refusal, ConnectionFinding expected)
    {
        using var incoming = new MemoryStream();
        incoming.WriteByte((byte)admission);
        Assert.True(BridgeMessageCodec.TryEncode(new Refused(refusal), out byte[] reply));
        await TransportFrame.WriteAsync(incoming, reply, CancellationToken.None);
        using var stream = new Transcript(incoming.ToArray());
        byte[] ticket = new byte[32];
        (Guid? id, ConnectionFinding? failure) = await JoinAsync(stream, ticket);
        Assert.Null(id);
        Assert.Equal(expected, failure);
        Assert.Equal(ticket, stream.Written[..32]);
        if (admission != 1)
            Assert.Equal(32, stream.Written.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClientRequiresANonEmptyBridgeAssignedIdAfterAdmissionAndVersion(bool empty)
    {
        Guid connectionId = empty ? Guid.Empty : Guid.NewGuid();
        using var incoming = new MemoryStream();
        incoming.WriteByte(1);
        Assert.True(BridgeMessageCodec.TryEncode(new Hello(), out byte[] reply));
        await TransportFrame.WriteAsync(incoming, reply, CancellationToken.None);
        await incoming.WriteAsync(connectionId.ToByteArray(bigEndian: true));
        using var stream = new Transcript(incoming.ToArray());
        (Guid? id, ConnectionFinding? finding) = await JoinAsync(stream, new byte[32]);
        if (empty)
        {
            Assert.Null(id);
            Assert.Equal(ConnectionFinding.InvalidReply, finding);
        }
        else
        {
            Assert.Equal(connectionId, id);
            Assert.Null(finding);
        }
    }

    private static Task<(Guid?, ConnectionFinding?)> JoinAsync(Stream stream, byte[] ticket)
        => TransportHandshake.JoinAsync(stream, ticket, CancellationToken.None);

    private static async Task<Guid> ConnectAsync(TicketStore tickets)
    {
        byte[] ticket = Assert.IsType<byte[]>(tickets.Issue());
        Assert.True(BridgeMessageCodec.TryEncode(new Hello(), out byte[] hello));
        using var incoming = new MemoryStream();
        await incoming.WriteAsync(ticket);
        await TransportFrame.WriteAsync(incoming, hello, CancellationToken.None);
        using var stream = new Transcript(incoming.ToArray());
        Guid id = Assert.IsType<Guid>(await AcceptAsync(stream, tickets));
        Assert.NotEqual(Guid.Empty, id);
        using var output = new MemoryStream(stream.Written);
        Assert.Equal(1, output.ReadByte());
        Assert.IsType<Hello>(BridgeMessageCodec.Decode(
            await TransportFrame.ReadAsync(output, CancellationToken.None)).Message);
        byte[] wireId = new byte[16];
        await output.ReadExactlyAsync(wireId);
        Assert.Equal(id, new Guid(wireId, bigEndian: true));
        return id;
    }

    private static Task<Guid?> AcceptAsync(Stream stream, TicketStore tickets)
        => TransportHandshake.AcceptAsync(stream, tickets, CancellationToken.None);

    private sealed class Transcript(byte[] bytes) : MemoryStream(bytes)
    {
        private readonly MemoryStream output = new();
        public byte[] Written => output.ToArray();
        public long BytesRead => Position;
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            output.WriteAsync(buffer, cancellationToken);
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                output.Dispose();
            base.Dispose(disposing);
        }
    }
}
