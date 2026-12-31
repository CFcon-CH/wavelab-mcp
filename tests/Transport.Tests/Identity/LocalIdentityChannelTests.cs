using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

public sealed class LocalIdentityChannelTests
{
    [Theory]
    [InlineData("user", "logon", 0x2000, false, false, true)]
    [InlineData("user", "logon", 0x3000, false, false, true)]
    [InlineData("other", "logon", 0x2000, false, false, false)]
    [InlineData("user", "other", 0x2000, false, false, false)]
    [InlineData("user", "logon", 0x1000, false, false, false)]
    [InlineData("user", "logon", 0x2000, true, false, false)]
    [InlineData("user", "logon", 0x2000, false, true, false)]
    [InlineData("user", null, 0x3000, false, false, false)]
    public void WindowsAdmissionRequiresUserLogonAndUnrestrictedMediumOrHigherToken(
        string user, string? logon, int integrity, bool appContainer, bool restricted, bool allowed)
    {
        Assert.Equal(allowed, LocalIdentityChannel.AllowsWindows("user", "logon", user, logon, integrity, appContainer, restricted));
    }

    [Theory]
    [InlineData(501u, 1000u, 1000u, true, true)]
    [InlineData(502u, 1000u, 1000u, true, false)]
    [InlineData(501u, 1000u, 1001u, true, false)]
    [InlineData(501u, 1000u, 1000u, false, false)]
    [InlineData(501u, 0u, 0u, true, false)]
    [InlineData(501u, uint.MaxValue, uint.MaxValue, true, false)]
    public void MacAdmissionRequiresKernelUidAndStableNonDefaultAuditProof(
        uint peerUid, uint ownSession, uint peerSession, bool unchanged, bool allowed)
    {
        Assert.Equal(allowed, LocalIdentityChannel.AllowsMac(501, ownSession, peerUid, peerSession, unchanged));
    }

    [Fact]
    public void ProofDisposalClearsOnlyTheSecret()
    {
        byte[] pin = [42];
        byte[] secret = [43];
        new LocalIdentityProof(pin, secret).Dispose();
        new LocalIdentityProof(pin, null).Dispose();
        Assert.Equal(42, pin[0]);
        Assert.Equal(0, secret[0]);
    }
}
