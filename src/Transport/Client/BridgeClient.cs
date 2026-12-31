using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Transport.Identity;
using WaveLab.Mcp.Transport.Listener;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Client;

public sealed class BridgeClient(LocalIdentityChannel local, Func<CancellationToken, Task<Stream>> dial, TimeProvider clock)
{
    private readonly ConnectionAttempts attempts = new(clock);

    public BridgeClient(LocalIdentityChannel local, TimeProvider clock) : this(local, DialAsync, clock) { }

    public BridgeClient(TimeProvider clock) : this(CurrentChannel(), clock) { }

    public Task<(ClientConnection? Connection, ConnectionFailure? Failure)?> ConnectSeriesAsync(CancellationToken cancellationToken) =>
        attempts.RunAsync(ConnectOnceAsync, cancellationToken);

    public async Task<(ClientConnection?, ConnectionFailure?)> ConnectOnceAsync(CancellationToken cancellationToken)
    {
        Stream transport;
        try
        {
            transport = await dial(cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return Fail(ConnectionFinding.NoListener);
        }
        catch (SocketException)
        {
            return Fail(ConnectionFinding.ClosedEarly);
        }

        SslStream? tls = null;
        bool transferred = false;
        try
        {
            using LocalIdentityProof? proof = await local.ReadAsync(true, cancellationToken).ConfigureAwait(false);
            if (proof is null)
                return Fail(ConnectionFinding.ClosedEarly);
            if (proof.Pin.Length != LocalIdentityChannel.PinBytes || proof.Ticket is not { Length: TicketStore.TicketBytes } ticket)
                return Fail(ConnectionFinding.InvalidReply);

            (tls, byte[]? different) = await PinnedTls.ConnectAsync(transport, proof.Pin, cancellationToken).ConfigureAwait(false);
            if (tls is null)
                return Fail(await RecheckPinAsync(different!, cancellationToken).ConfigureAwait(false));

            (Guid? identity, ConnectionFinding? finding) = await TransportHandshake.JoinAsync(tls, ticket, cancellationToken).ConfigureAwait(false);
            if (finding is { } refusal)
                return Fail(refusal);
            cancellationToken.ThrowIfCancellationRequested();
            var connected = new ClientConnection(tls, identity!.Value);
            transferred = true;
            return (connected, null);
        }
        catch (UnauthorizedAccessException)
        {
            return Fail(ConnectionFinding.CredentialRejected);
        }
        catch (AuthenticationException)
        {
            return Fail(ConnectionFinding.InvalidReply);
        }
        catch (IOException)
        {
            return Fail(ConnectionFinding.ClosedEarly);
        }
        catch (InvalidDataException)
        {
            return Fail(ConnectionFinding.InvalidReply);
        }
        catch (SocketException)
        {
            return Fail(ConnectionFinding.ClosedEarly);
        }
        finally
        {
            if (!transferred)
            {
                Stream unreleased = tls is null ? transport : tls;
                await unreleased.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<ConnectionFinding> RecheckPinAsync(byte[] presented, CancellationToken cancellationToken)
    {
        using LocalIdentityProof? fresh = await local.ReadAsync(false, cancellationToken).ConfigureAwait(false);
        if (fresh is null)
            return ConnectionFinding.ClosedEarly;
        if (fresh.Pin.Length != LocalIdentityChannel.PinBytes)
            return ConnectionFinding.InvalidReply;
        return CryptographicOperations.FixedTimeEquals(presented, fresh.Pin)
            ? ConnectionFinding.ClosedEarly : ConnectionFinding.ForeignListener;
    }

    private static (ClientConnection?, ConnectionFailure?) Fail(ConnectionFinding finding) =>
        (null, ConnectionErrors.BeforeFirstOrder(finding));

    private static LocalIdentityChannel CurrentChannel()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsIdentityChannel();
        if (OperatingSystem.IsMacOS())
            return new MacIdentityChannel();
        throw new PlatformNotSupportedException("Local WaveLab bridge admission is not available on this platform.");
    }

    private static async Task<Stream> DialAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(IPAddress.Loopback, BridgeListener.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
