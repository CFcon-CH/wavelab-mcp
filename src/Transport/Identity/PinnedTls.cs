using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace WaveLab.Mcp.Transport.Identity;

public static class PinnedTls
{
    private static readonly (SslProtocols, TlsCipherSuite)[] Allowed =
    [
        (SslProtocols.Tls12, TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256),
        (SslProtocols.Tls12, TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384),
        (SslProtocols.Tls13, TlsCipherSuite.TLS_AES_128_GCM_SHA256),
        (SslProtocols.Tls13, TlsCipherSuite.TLS_AES_256_GCM_SHA384),
        (SslProtocols.Tls13, TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256),
    ];

    private static SslProtocols Protocols => OperatingSystem.IsMacOS() ? SslProtocols.Tls12 : SslProtocols.Tls12 | SslProtocols.Tls13;

    public static async Task<SslStream> AcceptAsync(Stream transport, X509Certificate2 certificate, CancellationToken cancellationToken)
    {
        var tls = new SslStream(transport);
        try
        {
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                EnabledSslProtocols = Protocols,
                AllowRenegotiation = false,
                AllowTlsResume = false,
            }, cancellationToken).ConfigureAwait(false);
            VerifyNegotiation(tls.SslProtocol, tls.NegotiatedCipherSuite);
            return tls;
        }
        catch
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public static async Task<(SslStream?, byte[]?)> ConnectAsync(Stream transport, byte[] pin, CancellationToken cancellationToken)
    {
        byte[]? mismatchedPin = null;
        var tls = new SslStream(transport);
        try
        {
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "localhost",
                CertificateChainPolicy = new X509ChainPolicy
                {
                    DisableCertificateDownloads = true,
                    RevocationMode = X509RevocationMode.NoCheck,
                },
                EnabledSslProtocols = Protocols,
                AllowRenegotiation = false,
                AllowTlsResume = false,
                RemoteCertificateValidationCallback = (_, certificate, _, _) => CheckLeafFingerprint(certificate, pin, ref mismatchedPin),
            }, cancellationToken).ConfigureAwait(false);
            VerifyNegotiation(tls.SslProtocol, tls.NegotiatedCipherSuite);
            return (tls, null);
        }
        catch (AuthenticationException) when (mismatchedPin is not null)
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            return (null, mismatchedPin);
        }
        catch
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static bool CheckLeafFingerprint(X509Certificate? certificate, byte[] pin, ref byte[]? mismatchedPin)
    {
        if (certificate is null)
            return false;
        byte[] presented = certificate.GetCertHash(HashAlgorithmName.SHA256);
        if (CryptographicOperations.FixedTimeEquals(presented, pin))
            return true;
        mismatchedPin = presented;
        return false;
    }

    internal static void VerifyNegotiation(SslProtocols protocol, TlsCipherSuite cipher)
    {
        if (!Allowed.Contains((protocol, cipher)))
            throw new AuthenticationException("Unsupported bridge TLS negotiation.");
    }
}
