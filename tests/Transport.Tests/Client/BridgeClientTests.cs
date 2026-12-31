using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Transport.Client;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Client;

public sealed class BridgeClientTests
{
    [Theory]
    [InlineData(false, ConnectionFinding.ClosedEarly)]
    [InlineData(true, ConnectionFinding.CredentialRejected)]
    public async Task MissingOrRefusedLocalProofSendsNoBytes(bool denied, ConnectionFinding expected)
    {
        using var wire = new MemoryStream();
        var local = new LocalReader((_, _) => denied
            ? throw new UnauthorizedAccessException("private diagnostic")
            : ValueTask.FromResult<LocalIdentityProof?>(null));
        (IDisposable? connection, ConnectionFailure? failure) = await AttemptAsync(local, _ => Task.FromResult<Stream>(wire));
        Assert.Null(connection);
        Assert.Equal(ConnectionErrors.BeforeFirstOrder(expected), failure);
        Assert.Empty(wire.ToArray());
        Assert.True(Assert.Single(local.Reads));
    }

    [Fact]
    public async Task NoListenerDoesNotEvenReadTheLocalProof()
    {
        var local = new LocalReader((_, _) => throw new InvalidOperationException("Unexpected proof read"));
        var refused = new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused);
        (IDisposable? connection, ConnectionFailure? failure) = await AttemptAsync(local, _ => throw refused);
        Assert.Null(connection);
        Assert.Equal(ConnectionErrors.BeforeFirstOrder(ConnectionFinding.NoListener), failure);
        Assert.Empty(local.Reads);
    }

    [Theory]
    [InlineData(31, 32)]
    [InlineData(32, 31)]
    [InlineData(32, null)]
    public async Task IncompleteProofNeverStartsTlsOrSendsAnOrder(int pin, int? ticket)
    {
        using var wire = new MemoryStream();
        var local = new LocalReader((_, _) => ValueTask.FromResult<LocalIdentityProof?>(new(new byte[pin],
            ticket is { } length ? new byte[length] : null)));
        var (connection, failure) = await AttemptAsync(local, _ => Task.FromResult<Stream>(wire));
        Assert.Null(connection);
        Assert.Equal(ConnectionFinding.InvalidReply, failure?.Reason);
        Assert.Empty(wire.ToArray());
    }

    [Fact]
    public async Task OtherDialFailuresAreNotReportedAsMissingListeners()
    {
        var local = new LocalReader((_, _) => throw new InvalidOperationException("Unexpected proof read"));
        var (connection, failure) = await AttemptAsync(local, _ => throw new SocketException((int)SocketError.ConnectionReset));
        Assert.Null(connection);
        Assert.Equal(ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly), failure);
        Assert.Empty(local.Reads);
    }

    [Fact]
    public async Task MalformedIdentityReplyIsNotReportedAsMissingListener()
    {
        using var wire = new MemoryStream();
        var local = new LocalReader((_, _) => throw new InvalidDataException("Invalid fixture reply"));
        var (connection, failure) = await AttemptAsync(local, _ => Task.FromResult<Stream>(wire));
        Assert.Null(connection);
        Assert.Equal(ConnectionErrors.BeforeFirstOrder(ConnectionFinding.InvalidReply), failure);
        Assert.Empty(wire.ToArray());
    }

    [Fact]
    public async Task RejectedTicketNeverReturnsAUsableConnection()
    {
        using var certificate = TransportFixture.Certificate();
        using var tickets = new TicketStore(TimeProvider.System);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        listener.Start();
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token);
        using TcpClient server = await listener.AcceptTcpClientAsync(deadline.Token);
        Task accepting = RejectAsync();
        var local = new LocalReader((_, _) => ValueTask.FromResult<LocalIdentityProof?>(
            new(certificate.GetCertHash(HashAlgorithmName.SHA256), new byte[TicketStore.TicketBytes])));
        var adapter = new BridgeClient(local, _ => Task.FromResult<Stream>(client.GetStream()), TimeProvider.System);
        var (connection, failure) = await adapter.ConnectOnceAsync(deadline.Token);
        Assert.Null(connection);
        Assert.Equal(ConnectionErrors.BeforeFirstOrder(ConnectionFinding.CredentialRejected), failure);
        await accepting;

        async Task RejectAsync()
        {
            using var tls = await PinnedTls.AcceptAsync(server.GetStream(), certificate, deadline.Token);
            Assert.Null(await WaveLab.Mcp.Transport.Wire.TransportHandshake.AcceptAsync(tls, tickets, deadline.Token));
        }
    }

    [Fact]
    public async Task DeadTlsStreamNeverReceivesATicketAndLeftoverBufferIsCleared()
    {
        using var wire = new MemoryStream();
        byte[] ticket = Enumerable.Repeat((byte)0xF3, 32).ToArray();
        var local = new LocalReader((_, _) => ValueTask.FromResult<LocalIdentityProof?>(new(new byte[32], ticket)));
        (IDisposable? connection, ConnectionFailure? failure) = await AttemptAsync(local, _ => Task.FromResult<Stream>(wire));
        Assert.Null(connection);
        Assert.Equal(ErrorCode.Disconnected, failure?.Code);
        Assert.True(Assert.Single(local.Reads));
        Assert.False(wire.ToArray().AsSpan().IndexOf(Enumerable.Repeat((byte)0xF3, 32).ToArray()) >= 0,
            "Ticket bytes reached an unauthenticated stream.");
        Assert.All(ticket, value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData("missing", ConnectionFinding.ClosedEarly)]
    [InlineData("changed", ConnectionFinding.ClosedEarly)]
    [InlineData("foreign", ConnectionFinding.ForeignListener)]
    [InlineData("incomplete", ConnectionFinding.InvalidReply)]
    public async Task DifferentCertificateRequiresOnePinOnlyRecheckAndSendsNoTicket(string secondPin, ConnectionFinding expected)
    {
        using var certificate = TransportFixture.Certificate();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        listener.Start();
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, limit.Token);
        using TcpClient server = await listener.AcceptTcpClientAsync(limit.Token);
        var served = Task.Run(async () =>
        {
            try
            {
                using var remote = await PinnedTls.AcceptAsync(server.GetStream(), certificate, limit.Token);
                Assert.Equal(0, await remote.ReadAsync(new byte[32], limit.Token));
            }
            catch (Exception ex) when (ex is IOException or AuthenticationException)
            {
            }
        });
        byte[] suppliedTicket = Enumerable.Repeat((byte)31, TicketStore.TicketBytes).ToArray();
        byte[] pin = certificate.GetCertHash(HashAlgorithmName.SHA256);
        var local = new LocalReader((ticket, _) => ValueTask.FromResult<LocalIdentityProof?>(ticket
            ? new(new byte[32], suppliedTicket)
            : secondPin switch
            {
                "changed" => new(pin, null), "foreign" => new(new byte[32], null),
                "incomplete" => new(Array.Empty<byte>(), null), _ => null
            }));
        var adapter = new BridgeClient(local, _ => Task.FromResult<Stream>(client.GetStream()), TimeProvider.System);
        var (connection, failure) = await adapter.ConnectOnceAsync(limit.Token);
        Assert.Null(connection);
        Assert.Equal(expected, failure?.Reason);
        Assert.Collection(local.Reads, value => Assert.True(value), value => Assert.False(value));
        Assert.All(suppliedTicket, value => Assert.Equal(0, value));
        await served;
    }

    private static Task<(ClientConnection?, ConnectionFailure?)> AttemptAsync(
        LocalIdentityChannel local, Func<CancellationToken, Task<Stream>> dial) =>
        new BridgeClient(local, dial, TimeProvider.System).ConnectOnceAsync(CancellationToken.None);

    private sealed class LocalReader(Func<bool, CancellationToken, ValueTask<LocalIdentityProof?>> read) : LocalIdentityChannel
    {
        public List<bool> Reads { get; } = [];

        public override ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken)
        {
            Reads.Add(requestTicket);
            return read(requestTicket, cancellationToken);
        }

        public override ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
