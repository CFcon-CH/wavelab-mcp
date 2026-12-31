using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace WaveLab.Mcp.Transport.Identity;

public sealed class BridgeCertificate : IDisposable
{
    private readonly Action releaseKey;

    private BridgeCertificate(X509Certificate2 certificate, Action releaseKey)
    {
        Certificate = certificate;
        this.releaseKey = releaseKey;
    }

    public X509Certificate2 Certificate { get; }

    public static X509Certificate2 CreateLeaf(RSA key, TimeProvider clock)
    {
        var request = new CertificateRequest("CN=WaveLab local Bridge", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        DateTimeOffset start = clock.GetUtcNow();
        return request.CreateSelfSigned(start.AddMinutes(-1), start.AddDays(30));
    }

    [SupportedOSPlatform("windows")]
    public static BridgeCertificate CreateWindows(string userSid, TimeProvider clock) =>
        CreateWindows("WaveLabMCP.B1.Server", userSid, clock);

    [SupportedOSPlatform("windows")]
    internal static BridgeCertificate CreateWindows(string keyName, string userSid, TimeProvider clock)
    {
        var spec = new CngKeyCreationParameters
        {
            KeyCreationOptions = CngKeyCreationOptions.OverwriteExistingKey,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
        };
        spec.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
        CngKey stored = CngKey.Create(CngAlgorithm.Rsa, keyName, spec);
        try
        {
            // The owner must be able to replace a stale key after a new logon.
            // The local proof channel still enforces the logon SID independently.
            var descriptor = new RawSecurityDescriptor($"D:P(A;;GA;;;{userSid})(A;;GA;;;SY)");
            byte[] bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            const CngPropertyOptions daclSecurityInformation = (CngPropertyOptions)4;
            stored.SetProperty(new CngProperty("Security Descr", bytes, daclSecurityInformation));
            using var key = new RSACng(stored);
            return new BridgeCertificate(CreateLeaf(key, clock), () => DeleteKey(stored));
        }
        catch
        {
            DeleteKey(stored);
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void DeleteKey(CngKey key)
    {
        using (key)
            key.Delete();
    }

    [SupportedOSPlatform("macos")]
    public static BridgeCertificate CreateMac(TimeProvider clock)
    {
        using RSA key = RSA.Create(2048);
        using X509Certificate2 transient = CreateLeaf(key, clock);
        byte[] pfx = transient.Export(X509ContentType.Pkcs12);
        try
        {
            X509Certificate2 imported = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.DefaultKeySet);
            return new BridgeCertificate(imported, static () => { });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
    }

    public void Dispose()
    {
        Certificate.Dispose();
        releaseKey();
    }
}
