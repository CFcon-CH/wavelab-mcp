using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

public sealed class PinnedTlsTests
{
    [Fact]
    public void MissingPeerLeafCannotGiveEitherATrustedOrADifferentPin()
    {
        const System.Reflection.BindingFlags scope = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var check = typeof(PinnedTls).GetMethod("CheckLeafFingerprint", scope);
        Assert.NotNull(check);
        object?[] arguments = [null, new byte[32], null];
        Assert.False(Assert.IsType<bool>(check.Invoke(null, arguments)));
        Assert.Null(arguments[2]);
    }

    [Fact]
    public async Task ServerClosesTransportWhenHandshakeCannotComplete()
    {
        using var wire = new MemoryStream();
        using var certificate = WaveLab.Mcp.Transport.Tests.Client.TransportFixture.Certificate();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await PinnedTls.AcceptAsync(wire, certificate, cancelled.Token));
        Assert.False(wire.CanRead);
    }

    [Fact]
    public async Task ExactLeafPinPermitsAuthenticatedApplicationData()
    {
        using var fixture = new Pair();
        await fixture.ConnectSocketsAsync();
        byte[] pin = fixture.Certificate.GetCertHash(HashAlgorithmName.SHA256);
        var accepting = PinnedTls.AcceptAsync(fixture.Server, fixture.Certificate, fixture.Token);
        (SslStream? tls, byte[]? mismatch) = await PinnedTls.ConnectAsync(fixture.Client, pin, fixture.Token);
        using SslStream client = Assert.IsType<SslStream>(tls);
        using SslStream server = await accepting;
        Assert.Null(mismatch);
        await client.WriteAsync(new byte[] { 42 }, fixture.Token);
        byte[] received = new byte[1];
        await server.ReadExactlyAsync(received, fixture.Token);
        Assert.Equal(42, received[0]);
    }

    [Fact]
    public async Task WrongPinNeverReturnsAnApplicationStream()
    {
        using var fixture = new Pair();
        await fixture.ConnectSocketsAsync();
        var accepting = ObserveRejectedServerAsync(fixture);
        (SslStream? tls, byte[]? mismatch) = await PinnedTls.ConnectAsync(fixture.Client, new byte[32], fixture.Token);
        Assert.Null(tls);
        Assert.Equal(fixture.Certificate.GetCertHash(HashAlgorithmName.SHA256), mismatch);
        await accepting;
    }

    [Theory]
    [InlineData(SslProtocols.Tls12, TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256, true)]
    [InlineData(SslProtocols.Tls12, TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384, true)]
    [InlineData(SslProtocols.Tls13, TlsCipherSuite.TLS_AES_128_GCM_SHA256, true)]
    [InlineData(SslProtocols.Tls13, TlsCipherSuite.TLS_AES_256_GCM_SHA384, true)]
    [InlineData(SslProtocols.Tls13, TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256, true)]
    [InlineData(SslProtocols.None, TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256, false)]
    [InlineData(SslProtocols.Tls12, TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA256, false)]
    [InlineData(SslProtocols.Tls13, TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256, false)]
    public void NegotiationPolicyAllowsOnlyTheAgreedProtocolAndSuitePairs(SslProtocols protocol, TlsCipherSuite cipher, bool allowed)
    {
        var verify = typeof(PinnedTls).GetMethod("VerifyNegotiation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(verify);
        if (allowed)
            Assert.Null(Record.Exception(() => verify.Invoke(null, [protocol, cipher])));
        else
            Assert.IsType<AuthenticationException>(Assert.Throws<System.Reflection.TargetInvocationException>(
                () => verify.Invoke(null, [protocol, cipher])).InnerException);
    }

    private static async Task ObserveRejectedServerAsync(Pair fixture)
    {
        // With TLS 1.2 a rejection is seen during the server handshake; 1.3 may finish sooner.
        try
        {
            using SslStream server = await PinnedTls.AcceptAsync(fixture.Server, fixture.Certificate, fixture.Token);
            Assert.Equal(0, await server.ReadAsync(new byte[1], fixture.Token));
        }
        catch (AuthenticationException)
        {
        }
        catch (IOException)
        {
        }
    }

    private sealed class Pair : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly TcpClient client = new(AddressFamily.InterNetwork);
        private readonly CancellationTokenSource deadline = new(TimeSpan.FromSeconds(10));
        private TcpClient? accepted;
        public X509Certificate2 Certificate { get; } = CreateCertificate();
        public Stream Server => accepted!.GetStream();
        public Stream Client => client.GetStream();
        public CancellationToken Token => deadline.Token;

        public async Task ConnectSocketsAsync()
        {
            listener.Start();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, Token);
            accepted = await listener.AcceptTcpClientAsync(Token);
        }

        public void Dispose()
        {
            accepted?.Dispose();
            client.Dispose();
            listener.Dispose();
            Certificate.Dispose();
            deadline.Dispose();
        }

        private static X509Certificate2 CreateCertificate()
        {
            using RSA key = RSA.Create(2048);
            var request = new CertificateRequest("CN=WaveLab isolated test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using X509Certificate2 generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(10));
            byte[] pfx = generated.Export(X509ContentType.Pkcs12);
            try
            {
                return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.DefaultKeySet);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pfx);
            }
        }
    }
}
