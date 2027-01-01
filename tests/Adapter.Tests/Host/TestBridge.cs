using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Transport.Client;
using WaveLab.Mcp.Transport.Identity;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Adapter.Tests.Host;

public enum Peer
{
    Bridge,
    Foreign,
    WrongTicket,
    WrongVersion,
    Silent,
    ClosesEarly,
    AnswersInvalid,
}

/// <summary>A bridge on a free port with the real handshake, or a peer that fails it in one particular way.</summary>
internal sealed class TestBridge : LocalIdentityChannel, IAsyncDisposable
{
    public static readonly SessionStatus Status =
        new(SessionState.Ready, TimeSpan.FromMilliseconds(2500), 7, 3, BlockScope.None, new BridgeBuildInfo("1.2.3.4", "windows-x64"));

    private static readonly X509Certificate2 Certificate = CreateCertificate();
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly TicketStore tickets = new(TimeProvider.System);
    private readonly CancellationTokenSource stop = new();
    private readonly Peer peer;
    private readonly Task accepting;
    private int left;

    public TestBridge(Peer peer = Peer.Bridge)
    {
        this.peer = peer;
        listener.Start();
        accepting = AcceptAsync();
    }

    public ConcurrentQueue<BridgeMessage> Received { get; } = new();

    /// <summary>Connections that the other side has ended.</summary>
    public int Left => Volatile.Read(ref left);

    /// <summary>The bytes of the answer. Null closes the connection, an empty answer means silence.</summary>
    public Func<BridgeMessage, byte[]?> Answer { get; set; } = AnswerWith(Status);

    public static Func<BridgeMessage, byte[]?> AnswerWith(SessionStatus status, BlockFinding? session = null, params CapabilityFinding[] capabilities) =>
        message => Encode(message switch
        {
            StatusRequest request => new StatusReport(request.CorrelationId, status),
            DiagnosticsRequest request => new DiagnosticsReport(request.CorrelationId, session, capabilities),
            _ => throw new InvalidOperationException("Unexpected message"),
        });

    public static byte[] Encode(BridgeMessage message)
    {
        Assert.True(BridgeMessageCodec.TryEncode(message, out byte[] payload));
        return payload;
    }

    public BridgeClient CreateClient() => new(this, DialAsync, TimeProvider.System);

    /// <summary>A client for a port on which nothing listens.</summary>
    public static BridgeClient CreateLonelyClient() => new(new Adapter.Host.NoLocalIdentity(), DialClosedPortAsync, TimeProvider.System);

    public override ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken)
    {
        byte[] pin = peer == Peer.Foreign ? new byte[PinBytes] : Certificate.GetCertHash(HashAlgorithmName.SHA256);
        byte[]? ticket = peer == Peer.WrongTicket ? new byte[TicketStore.TicketBytes] : tickets.Issue();
        return ValueTask.FromResult<LocalIdentityProof?>(new(pin, requestTicket ? ticket : null));
    }

    public override ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await accepting;
        listener.Stop();
        tickets.Dispose();
        stop.Dispose();
    }

    private async Task<Stream> DialAsync(CancellationToken token) => await ConnectAsync((IPEndPoint)listener.LocalEndpoint, token);

    private static async Task<Stream> DialClosedPortAsync(CancellationToken token)
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var free = (IPEndPoint)probe.LocalEndpoint;
        probe.Stop();
        return await ConnectAsync(free, token);
    }

    private static async Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(endpoint, token);
        return new NetworkStream(socket, ownsSocket: true);
    }

    private async Task AcceptAsync()
    {
        var served = new List<Task>();
        try
        {
            while (true)
                served.Add(ServeAsync(await listener.AcceptTcpClientAsync(stop.Token)));
        }
        catch (OperationCanceledException)
        {
            await Task.WhenAll(served);
        }
    }

    private async Task ServeAsync(TcpClient accepted)
    {
        using (accepted)
        {
            try
            {
                if (peer == Peer.Silent)
                    await Task.Delay(Timeout.Infinite, stop.Token);
                if (peer == Peer.ClosesEarly)
                    return;
                await using SslStream tls = await PinnedTls.AcceptAsync(accepted.GetStream(), Certificate, stop.Token);
                if (peer is Peer.WrongVersion or Peer.AnswersInvalid)
                    await AnswerHelloAsync(tls);
                else if (await TransportHandshake.AcceptAsync(tls, tickets, stop.Token) is not null)
                    await AnswerRequestsAsync(tls);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
                // The other side ended this connection, or the test did.
                Interlocked.Increment(ref left);
            }
        }
    }

    private async Task AnswerHelloAsync(SslStream tls)
    {
        await tls.ReadExactlyAsync(new byte[TicketStore.TicketBytes], stop.Token);
        await tls.WriteAsync(new byte[] { 1 }, stop.Token);
        await TransportFrame.ReadAsync(tls, stop.Token);
        string reply = peer == Peer.WrongVersion ? """{"type":"hello","protocol_version":2}""" : "invalid";
        await TransportFrame.WriteAsync(tls, Encoding.UTF8.GetBytes(reply), stop.Token);
        await tls.ReadExactlyAsync(new byte[1], stop.Token);
    }

    private async Task AnswerRequestsAsync(SslStream tls)
    {
        while (true)
        {
            var message = BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(tls, stop.Token)).Message!;
            Received.Enqueue(message);
            if (Answer(message) is not { } answer)
                return;
            if (answer.Length > 0)
                await TransportFrame.WriteAsync(tls, answer, stop.Token);
        }
    }

    private static X509Certificate2 CreateCertificate()
    {
        using RSA key = RSA.Create(2048);
        using X509Certificate2 transient = BridgeCertificate.CreateLeaf(key, TimeProvider.System);
        return X509CertificateLoader.LoadPkcs12(transient.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.DefaultKeySet);
    }
}
