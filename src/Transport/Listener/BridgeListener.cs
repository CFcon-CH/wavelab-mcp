using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Transport.Identity;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Listener;

/// <summary>Holds the session ownership and the sole TCP listener for the same lifetime.</summary>
public sealed class BridgeListener : IDisposable
{
    public const int Port = 7730;
    private readonly Socket listener;
    private ISessionOwnership? ownership;

    private BridgeListener(Socket listener, ISessionOwnership ownership)
    {
        this.listener = listener;
        this.ownership = ownership;
    }

    public static async Task<ErrorCode?> ServeAsync(ISessionOwnership ownership,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports reports,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        (BridgeListener? reserved, ErrorCode? failure) = Reserve(ownership);
        using var owned = reserved;
        if (owned is null)
            return failure;

        if (OperatingSystem.IsWindows())
        {
            var identity = new WindowsIdentityChannel();
            using var certificate = BridgeCertificate.CreateWindows(identity.User, clock);
            await owned.ServeCoreAsync(identity, certificate.Certificate, dispatch, reports, clock, cancellationToken).ConfigureAwait(false);
            return null;
        }
        if (OperatingSystem.IsMacOS())
        {
            using var certificate = BridgeCertificate.CreateMac(clock);
            await owned.ServeCoreAsync(new MacIdentityChannel(), certificate.Certificate, dispatch, reports, clock, cancellationToken).ConfigureAwait(false);
            return null;
        }
        return ErrorCode.InstallationUnproven;
    }

    internal static async Task<ErrorCode?> ServeWithLocalIdentityAsync(ISessionOwnership ownership, LocalIdentityChannel local,
        Func<X509Certificate2> createCertificate, Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch,
        ConnectionReports reports, TimeProvider clock, CancellationToken cancellationToken)
    {
        (BridgeListener? reserved, ErrorCode? failure) = Reserve(ownership);
        using var owned = reserved;
        if (owned is null)
            return failure;
        using var certificate = createCertificate();
        await owned.ServeCoreAsync(local, certificate, dispatch, reports, clock, cancellationToken).ConfigureAwait(false);
        return null;
    }

    private async Task ServeCoreAsync(LocalIdentityChannel local, X509Certificate2 certificate,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports reports,
        TimeProvider clock, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var tickets = new TicketStore(clock);
        byte[] pin = certificate.GetCertHash(HashAlgorithmName.SHA256);
        await using var issuer = await local.OpenIssuerAsync(pin, tickets, stop.Token).ConfigureAwait(false);
        var active = new List<Task>();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (active.Count == 16)
                {
                    Task done = await Task.WhenAny(active).ConfigureAwait(false);
                    active.Remove(done);
                    await done.ConfigureAwait(false);
                }
                Socket peer = await AcceptPeerAsync(listener.AcceptAsync, stop.Token).ConfigureAwait(false);
                active.Add(HandleAsync(peer, certificate, tickets, dispatch, reports, clock, stop.Token));
                for (int i = active.Count - 1; i >= 0; i--)
                {
                    if (active[i].IsCompleted)
                    {
                        await active[i].ConfigureAwait(false);
                        active.RemoveAt(i);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(active).ConfigureAwait(false);
        }
    }

    internal static async ValueTask<Socket> AcceptPeerAsync(Func<CancellationToken, ValueTask<Socket>> accept, CancellationToken token)
    {
        while (true)
        {
            try
            {
                return await accept(token).ConfigureAwait(false);
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted)
            {
                // The pending peer vanished; the listening socket remains usable.
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.OperationAborted && token.IsCancellationRequested)
            {
                // On Windows an accept that is cancelled while it starts reports the aborted I/O instead of the cancellation.
                throw new OperationCanceledException(ex.Message, ex, token);
            }
        }
    }

    private static async Task HandleAsync(Socket peer, X509Certificate2 certificate, TicketStore tickets,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports reports,
        TimeProvider clock, CancellationToken token)
    {
        using (peer)
        using (var deadline = new CancellationTokenSource(ReconnectPolicy.AttemptLimit, clock))
        using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token))
        {
            try
            {
                using var network = new NetworkStream(peer);
                using SslStream tls = await PinnedTls.AcceptAsync(network, certificate, handshake.Token).ConfigureAwait(false);
                Guid? id = await TransportHandshake.AcceptAsync(tls, tickets, handshake.Token).ConfigureAwait(false);
                if (id is { } admitted)
                    await BridgeConnection.ServeAsync(tls, admitted, dispatch, reports, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or AuthenticationException or OperationCanceledException)
            {
                // A failed handshake or broken stream only closes this connection.
            }
        }
    }

    public static (BridgeListener? Listener, ErrorCode? Failure) Reserve(ISessionOwnership ownership)
    {
        if (ownership.Acquire() is { } failure)
            return (null, failure);

        Socket? socket = null;
        bool transferred = false;
        try
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(IPAddress.Loopback, Port));
            socket.Listen(16);
            var reservation = new BridgeListener(socket, ownership);
            transferred = true;
            return (reservation, null);
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
        {
            return (null, ErrorCode.PortInUse);
        }
        finally
        {
            if (!transferred)
            {
                socket?.Dispose();
                ownership.Dispose();
            }
        }
    }

    public void Dispose()
    {
        ISessionOwnership? held = Interlocked.Exchange(ref ownership, null);
        if (held is null)
            return;
        try
        {
            listener.Dispose();
        }
        finally
        {
            held.Dispose();
        }
    }
}
