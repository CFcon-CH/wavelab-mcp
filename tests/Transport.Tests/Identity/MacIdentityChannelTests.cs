using System.Net.Sockets;
using System.Reflection;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

[Collection("WaveLab B1 OS endpoint")]
public sealed class MacIdentityChannelTests
{
    [Fact]
    public async Task UnixSocketProvesCurrentUidAndAuditSessionBeforeIssuingATicket()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Type? type = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.MacIdentityChannel");
        Assert.NotNull(type);
        var channel = Assert.IsAssignableFrom<LocalIdentityChannel>(Activator.CreateInstance(type));
        using var store = new TicketStore(TimeProvider.System);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        byte[] pin = new byte[32];
        pin[0] = 42;
        Assert.Null(await channel.ReadAsync(true, limit.Token));
        await using var issuer = await channel.OpenIssuerAsync(pin, store, limit.Token);
        for (int i = 0; i < 10; i++)
        {
            using var proof = await channel.ReadAsync(true, limit.Token);
            Assert.NotNull(proof);
            Assert.Equal(pin, proof.Pin);
            Assert.True(store.Consume(Assert.IsType<byte[]>(proof.Ticket)));
        }
        using var refresh = await channel.ReadAsync(false, limit.Token);
        Assert.NotNull(refresh);
        Assert.Equal(pin, refresh.Pin);
        Assert.Null(refresh.Ticket);
        for (int i = 0; i < 64; i++)
            Assert.NotNull(store.Issue());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await channel.ReadAsync(true, limit.Token));
    }

    [Fact]
    public void MissingAccountAndDisconnectedSocketNeverYieldMacProof()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Type native = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.MacNative", throwOnError: true)!;
        const BindingFlags methods = BindingFlags.NonPublic | BindingFlags.Static;
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
            native.GetMethod("AccountHome", methods)!.Invoke(null, [uint.MaxValue])).InnerException);
        using var disconnected = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
            native.GetMethod("ReadPeer", methods)!.Invoke(null, [disconnected])).InnerException);
    }
}
