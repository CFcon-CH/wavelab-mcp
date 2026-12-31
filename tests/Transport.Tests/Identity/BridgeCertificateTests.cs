using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

[Collection("WaveLab B1 OS endpoint")]
public sealed class BridgeCertificateTests
{
    [Fact]
    public void SeparateServerKeysProduceSeparateLeafPinsWithoutClientKeys()
    {
        using RSA first = RSA.Create(2048);
        using RSA next = RSA.Create(2048);
        using X509Certificate2 a = CreateLeaf(first);
        using X509Certificate2 b = CreateLeaf(next);
        Assert.True(a.HasPrivateKey);
        Assert.True(b.HasPrivateKey);
        Assert.False(a.GetCertHash(HashAlgorithmName.SHA256).AsSpan().SequenceEqual(b.GetCertHash(HashAlgorithmName.SHA256)));
    }

    [Fact]
    public void WindowsRefusesUnusableDaclAndDeletesTheKeyCreatedForIt()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Exception? refusal = null;
        try
        {
            using var unexpected = BridgeCertificate.CreateWindows("invalid-sid", TimeProvider.System);
        }
        catch (ArgumentException expected)
        {
            refusal = expected;
        }
        Assert.IsType<ArgumentException>(refusal, exactMatch: false);
        Assert.False(CngKey.Exists("WaveLabMCP.B1.Server"));
    }

    [Fact]
    public void WindowsReplacesStaleKeyWithPriorLogonDacl()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string name = $"WaveLabMCP.B1.Test.{Guid.NewGuid():N}";
        using CngKey stale = CngKey.Create(CngAlgorithm.Rsa, name);
        using var original = new RSACng(stale);
        byte[] prior = original.ExportSubjectPublicKeyInfo();
        var acl = new RawSecurityDescriptor("D:P(A;;GA;;;S-1-5-5-0-1)(A;;GA;;;SY)");
        byte[] bytes = new byte[acl.BinaryLength];
        acl.GetBinaryForm(bytes, 0);
        stale.SetProperty(new CngProperty("Security Descr", bytes, (CngPropertyOptions)4));
        var native = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.WindowsNative")!;
        var (_, logon) = ((string, string))native.GetMethod("CurrentIdentity", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        var create = typeof(BridgeCertificate).GetMethod("CreateWindows", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool replaced = false;
        try
        {
            using var certificate = Assert.IsType<BridgeCertificate>(create.Invoke(null, [name, logon, TimeProvider.System]));
            replaced = true;
            using RSA? replacement = certificate.Certificate.GetRSAPublicKey();
            Assert.NotNull(replacement);
            Assert.False(prior.AsSpan().SequenceEqual(replacement.ExportSubjectPublicKeyInfo()));
        }
        finally
        {
            if (!replaced)
                stale.Delete();
        }
        Assert.False(CngKey.Exists(name));
    }

    private static X509Certificate2 CreateLeaf(RSA key)
    {
        Type? type = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.BridgeCertificate");
        Assert.NotNull(type);
        MethodInfo? make = type.GetMethod("CreateLeaf");
        Assert.NotNull(make);
        return Assert.IsType<X509Certificate2>(make.Invoke(null, [key, TimeProvider.System]));
    }
}
