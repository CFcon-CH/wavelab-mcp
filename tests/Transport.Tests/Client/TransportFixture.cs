using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Client;

internal sealed class TransportFixture(Action? onOpen = null) : LocalIdentityChannel
{
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private byte[]? pin;
    private TicketStore? store;

    public Task Ready => ready.Task;
    public static X509Certificate2 Certificate()
    {
        using RSA key = RSA.Create(2048);
        using X509Certificate2 transient = BridgeCertificate.CreateLeaf(key, TimeProvider.System);
        byte[] bytes = transient.Export(X509ContentType.Pkcs12);
        try
        {
            return X509CertificateLoader.LoadPkcs12(bytes, null, X509KeyStorageFlags.DefaultKeySet);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public override ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken) =>
        ValueTask.FromResult<LocalIdentityProof?>(new(pin!, requestTicket ? store!.Issue() : null));

    public override ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken)
    {
        this.pin = pin;
        store = tickets;
        onOpen?.Invoke();
        ready.TrySetResult();
        return ValueTask.FromResult<IAsyncDisposable>(new Resources());
    }

    private sealed class Resources : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
