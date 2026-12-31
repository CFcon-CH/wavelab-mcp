using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Listener;

namespace WaveLab.Mcp.Transport.Identity;

[SupportedOSPlatform("macos")]
public sealed class MacIdentityChannel : LocalIdentityChannel
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public override async ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken)
    {
        uint uid = MacNative.EffectiveUid();
        uint session = OwnSession();
        string path = PathFor(uid, create: false);
        if (MacNative.ReadNode(path) is not { } existing)
            return null;
        RequireOwnedSocket(existing, uid);
        using var socket = UnixSocket();
        await ConnectLocalAsync(() => socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancellationToken)).ConfigureAwait(false);
        using var stream = new NetworkStream(socket);
        await stream.WriteAsync(new byte[] { requestTicket ? (byte)1 : (byte)0 }, cancellationToken).ConfigureAwait(false);
        byte[] flag = new byte[1];
        await stream.ReadExactlyAsync(flag, cancellationToken).ConfigureAwait(false);
        if (flag[0] != 1)
            throw new UnauthorizedAccessException("Local identity refused.");
        var peer = MacNative.ReadPeer(socket);
        byte[] pin = new byte[PinBytes];
        byte[]? ticket = requestTicket ? new byte[TicketStore.TicketBytes] : null;
        try
        {
            await stream.ReadExactlyAsync(pin, cancellationToken).ConfigureAwait(false);
            if (ticket is not null)
                await stream.ReadExactlyAsync(ticket, cancellationToken).ConfigureAwait(false);
            RequireSamePeer(socket, uid, session, peer);
            await stream.WriteAsync(new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
            var proof = new LocalIdentityProof(pin, ticket);
            ticket = null;
            return proof;
        }
        finally
        {
            if (ticket is not null)
                CryptographicOperations.ZeroMemory(ticket);
        }
    }

    private static async ValueTask ConnectLocalAsync(Func<ValueTask> dial)
    {
        try
        {
            await dial().ConfigureAwait(false);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
        {
            throw new UnauthorizedAccessException("The local identity channel is inaccessible.");
        }
    }

    public override ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken)
    {
        uint uid = MacNative.EffectiveUid();
        uint session = OwnSession();
        string path = PathFor(uid, create: true);
        if (MacNative.ReadNode(path) is { } existing)
        {
            RequireOwnedSocket(existing, uid);
            File.Delete(path);
        }
        return ValueTask.FromResult(TransferListener(UnixSocket(), socket =>
        {
            socket.Bind(new UnixDomainSocketEndPoint(path));
            socket.Listen(8);
            return new Issuer(socket, uid, session, pin, tickets, cancellationToken);
        }));
    }

    private static IAsyncDisposable TransferListener(Socket socket, Func<Socket, IAsyncDisposable> initialize)
    {
        try
        {
            return initialize(socket);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static Socket UnixSocket() => new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

    private static uint OwnSession() => RequireAuditSession(MacNative.CurrentSession());

    private static uint RequireAuditSession(uint session)
    {
        if (session is 0 or uint.MaxValue)
            throw new UnauthorizedAccessException("No non-default local audit session.");
        return session;
    }

    private static string PathFor(uint uid, bool create)
    {
        (string support, string parent, string directory, string path) = ResolveEndpoint(MacNative.AccountHome(uid));
        foreach (string folder in new[] { support, parent, directory })
        {
            if (create && MacNative.ReadNode(folder) is null)
                Directory.CreateDirectory(folder, OwnerOnly);
            if (MacNative.ReadNode(folder) is not { } entry)
                break;
            RequirePrivateDirectory(entry, uid, endpointDirectory: folder == directory);
        }
        return path;
    }

    private static (string Support, string Parent, string Directory, string Path) ResolveEndpoint(string home)
    {
        string support = Path.Combine(home, "Library", "Application Support");
        string parent = Path.Combine(support, "WaveLabMCP");
        string directory = Path.Combine(parent, "b1");
        string path = Path.Combine(directory, "identity.sock");
        if (!Path.IsPathFullyQualified(home) || Encoding.UTF8.GetByteCount(path) >= 104)
            throw new UnauthorizedAccessException("Unsupported local identity path.");
        return (support, parent, directory, path);
    }

    private static void RequirePrivateDirectory(MacNative.Node entry, uint uid, bool endpointDirectory)
    {
        if (entry.Kind != MacNative.DirectoryNode || entry.Owner != uid ||
            (endpointDirectory ? (entry.Mode & 0x1ff) != 0x1c0 : (entry.Mode & 0x12) != 0))
            throw new UnauthorizedAccessException("Local identity directory is not private.");
    }

    private static void RequireOwnedSocket(MacNative.Node entry, uint uid)
    {
        if (entry.Kind != MacNative.SocketNode || entry.Owner != uid)
            throw new UnauthorizedAccessException("Local identity socket is not owned by the account.");
    }

    private static void RequireSamePeer(Socket socket, uint uid, uint session, (uint Uid, uint Session, byte[] Token) first) =>
        VerifyPeerSnapshots(uid, session, first, MacNative.ReadPeer(socket));

    private static void VerifyPeerSnapshots(uint uid, uint session, (uint Uid, uint Session, byte[] Token) first,
        (uint Uid, uint Session, byte[] Token) last)
    {
        if (!AllowsMac(uid, session, last.Uid, last.Session, first.Token.AsSpan().SequenceEqual(last.Token)) || first.Uid != last.Uid)
            throw new UnauthorizedAccessException("Local peer does not match the current session.");
    }

    private sealed class Issuer : IAsyncDisposable
    {
        private readonly Socket listener;
        private readonly CancellationTokenSource stop;
        private readonly Task loop;

        public Issuer(Socket listener, uint uid, uint session, byte[] pin, TicketStore tickets, CancellationToken token)
        {
            this.listener = listener;
            stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            loop = RunAsync(uid, session, pin, tickets, stop.Token);
        }

        private async Task RunAsync(uint uid, uint session, byte[] pin, TicketStore tickets, CancellationToken stopToken)
        {
            while (!stopToken.IsCancellationRequested)
            {
                using Socket peer = await BridgeListener.AcceptPeerAsync(listener.AcceptAsync, stopToken).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
                deadline.CancelAfter(ReconnectPolicy.AttemptLimit);
                try
                {
                    await AnswerAsync(peer, uid, session, pin, tickets, deadline.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
                {
                    // Incomplete local requests are isolated to their connection.
                }
            }
        }

        private static async Task AnswerAsync(Socket peer, uint uid, uint session, byte[] pin, TicketStore tickets, CancellationToken token)
        {
            using var stream = new NetworkStream(peer);
            byte[] request = new byte[1];
            await stream.ReadExactlyAsync(request, token).ConfigureAwait(false);
            bool authorized = TryAuthorizeRequest(() =>
            {
                var before = MacNative.ReadPeer(peer);
                RequireSamePeer(peer, uid, session, before);
                return true;
            }, request[0]);
            byte[]? ticket = authorized && request[0] == 1 ? tickets.Issue() : null;
            bool provided = authorized && (request[0] == 0 || ticket is not null);
            try
            {
                await stream.WriteAsync(new byte[] { provided ? (byte)1 : (byte)0 }, token).ConfigureAwait(false);
                if (!provided)
                    return;
                await stream.WriteAsync(pin, token).ConfigureAwait(false);
                if (ticket is not null)
                    await stream.WriteAsync(ticket, token).ConfigureAwait(false);
                // XNU needs a connected peer for LOCAL_PEERTOKEN even when its data is still buffered.
                await stream.ReadExactlyAsync(request, token).ConfigureAwait(false);
            }
            finally
            {
                if (ticket is not null)
                    CryptographicOperations.ZeroMemory(ticket);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                listener.Dispose();
                stop.Dispose();
            }
        }
    }
}
