using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Transport.Identity;

[SupportedOSPlatform("windows")]
public sealed class WindowsIdentityChannel : LocalIdentityChannel
{
    private readonly (string User, string Logon) identity = WindowsNative.CurrentIdentity();
    internal string Logon => identity.Logon;
    private string Prefix => $@"\\.\pipe\WaveLabMCP.B1.{identity.Logon}";

    public override async ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken)
    {
        byte[] request = new byte[17];
        request[0] = requestTicket ? (byte)1 : (byte)0;
        RandomNumberGenerator.Fill(request.AsSpan(1));
        string callback = Callback(request);
        using NamedPipeServerStream returned = WindowsNative.OpenServer(callback, identity.Logon);
        using NamedPipeClientStream? outgoing = await WindowsNative.OpenClientAsync(Prefix, cancellationToken).ConfigureAwait(false);
        if (outgoing is null)
            return null;
        await outgoing.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        byte[] reply = new byte[1];
        await outgoing.ReadExactlyAsync(reply, cancellationToken).ConfigureAwait(false);
        if (reply[0] != 1)
            throw new UnauthorizedAccessException("Windows local identity refused.");

        await returned.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
        byte[] pin = new byte[PinBytes];
        await returned.ReadExactlyAsync(pin, cancellationToken).ConfigureAwait(false);
        WindowsNative.Require(WindowsNative.IsKnownPeer(returned, identity.User, identity.Logon));
        if (!requestTicket)
        {
            await outgoing.WriteAsync(new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
            return new LocalIdentityProof(pin, null);
        }

        return await ReadTicketProofAsync(outgoing, pin, cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<LocalIdentityProof> ReadTicketProofAsync(Stream outgoing, byte[] pin, CancellationToken cancellationToken)
    {
        byte[] ticket = new byte[TicketStore.TicketBytes];
        try
        {
            await outgoing.ReadExactlyAsync(ticket, cancellationToken).ConfigureAwait(false);
            await outgoing.WriteAsync(new byte[] { 1 }, cancellationToken).ConfigureAwait(false);
            return new LocalIdentityProof(pin, ticket);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(ticket);
            throw;
        }
    }

    public override ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IAsyncDisposable>(new Issuer(this, WindowsNative.OpenServer(Prefix, identity.Logon), pin, tickets, cancellationToken));

    private string Callback(byte[] request) => $"{Prefix}.return.{Convert.ToHexString(request.AsSpan(1))}";

    private static async Task WaitForPeerAsync(Func<CancellationToken, Task> wait, Action reset, CancellationToken token)
    {
        const int noData = unchecked((int)0x800700E8); // HRESULT_FROM_WIN32(ERROR_NO_DATA)
        while (true)
        {
            try
            {
                await wait(token).ConfigureAwait(false);
                return;
            }
            catch (IOException ex) when (ex.HResult == noData)
            {
                reset();
            }
        }
    }

    private sealed class Issuer : IAsyncDisposable
    {
        private readonly NamedPipeServerStream server;
        private readonly CancellationTokenSource stop;
        private readonly Task loop;

        public Issuer(WindowsIdentityChannel channel, NamedPipeServerStream server, byte[] pin, TicketStore tickets, CancellationToken token)
        {
            this.server = server;
            stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            loop = RunAsync(channel, pin, tickets, stop.Token);
        }

        private async Task RunAsync(WindowsIdentityChannel channel, byte[] pin, TicketStore tickets, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                await WaitForPeerAsync(server.WaitForConnectionAsync, () => WindowsNative.ResetPendingPipe(server), token)
                    .ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(ReconnectPolicy.AttemptLimit);
                try
                {
                    await AnswerAsync(channel, pin, tickets, deadline.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
                {
                    // An incomplete or refused peer does not release the pipe name.
                }
                finally
                {
                    server.Disconnect();
                }
            }
        }

        private async Task AnswerAsync(WindowsIdentityChannel channel, byte[] pin, TicketStore tickets, CancellationToken token)
        {
            byte[] request = new byte[17];
            await server.ReadExactlyAsync(request, token).ConfigureAwait(false);
            bool authorized = TryAuthorizeRequest(() =>
                WindowsNative.IsKnownPeer(server, channel.identity.User, channel.identity.Logon), request[0]);
            using NamedPipeClientStream? callback = authorized
                ? await WindowsNative.OpenClientAsync(channel.Callback(request), token).ConfigureAwait(false) : null;
            byte[]? ticket = callback is not null && request[0] == 1 ? tickets.Issue() : null;
            bool accepted = callback is not null && (request[0] == 0 || ticket is not null);
            try
            {
                await server.WriteAsync(new byte[] { accepted ? (byte)1 : (byte)0 }, token).ConfigureAwait(false);
                if (accepted)
                {
                    await callback!.WriteAsync(pin, token).ConfigureAwait(false);
                    if (ticket is not null)
                        await server.WriteAsync(ticket, token).ConfigureAwait(false);
                }
                // Disconnect discards unread pipe bytes; hold the instance until the client acknowledges receipt.
                byte[] done = new byte[1];
                await server.ReadExactlyAsync(done, token).ConfigureAwait(false);
            }
            finally
            {
                if (ticket is not null)
                    CryptographicOperations.ZeroMemory(ticket);
            }
        }

        private void Release()
        {
            server.Dispose();
            stop.Dispose();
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
                Release();
            }
        }
    }
}
