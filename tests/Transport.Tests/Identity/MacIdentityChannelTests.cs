using System.Net.Sockets;
using System.Reflection;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

[Collection("WaveLab B1 OS endpoint")]
public sealed class MacIdentityChannelTests
{
    [Fact]
    public async Task CancelledIssuerPreservesUnrelatedFileAtItsEndpoint()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        string endpoint = NativeEndpoint();
        LocalIdentityChannel channel = new MacIdentityChannel();
        using var store = new TicketStore(TimeProvider.System);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        IAsyncDisposable issuer = await channel.OpenIssuerAsync(new byte[32], store, stopped.Token);
        await issuer.DisposeAsync();
        Assert.Null(await channel.ReadAsync(false, CancellationToken.None));

        await using var marker = new FileStream(endpoint, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            marker.WriteByte(42);
            marker.Flush();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                await channel.OpenIssuerAsync(new byte[32], store, CancellationToken.None));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                await channel.ReadAsync(true, CancellationToken.None));
            marker.Position = 0;
            Assert.Equal(42, marker.ReadByte());
        }
        finally
        {
            File.Delete(endpoint);
        }
    }

    [Fact]
    public async Task IssuerReclaimsAnOwnedStaleSocket()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var store = new TicketStore(TimeProvider.System);
        var channel = new MacIdentityChannel();
        byte[] pin = new byte[32];
        IAsyncDisposable initial = await channel.OpenIssuerAsync(pin, store, deadline.Token);
        await initial.DisposeAsync();
        string endpoint = NativeEndpoint();
        string oldName = Path.Combine(Path.GetDirectoryName(endpoint)!, $"s{Guid.NewGuid().ToString("N")[..8]}");
        using (var old = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            old.Bind(new UnixDomainSocketEndPoint(oldName));
            File.Move(oldName, endpoint);
        }
        try
        {
            await using var replacement = await channel.OpenIssuerAsync(pin, store, deadline.Token);
            using var proof = await channel.ReadAsync(false, deadline.Token);
            Assert.NotNull(proof);
            Assert.Equal(pin, proof.Pin);
        }
        finally
        {
            File.Delete(endpoint);
        }
    }

    [Fact]
    public async Task IssuerContinuesAfterAnIncompleteLocalRequest()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var store = new TicketStore(TimeProvider.System);
        var channel = new MacIdentityChannel();
        byte[] pin = Enumerable.Repeat((byte)17, 32).ToArray();
        await using var issuer = await channel.OpenIssuerAsync(pin, store, deadline.Token);
        using (var incomplete = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            await incomplete.ConnectAsync(new UnixDomainSocketEndPoint(NativeEndpoint()), deadline.Token);
            incomplete.Shutdown(SocketShutdown.Send);
            Assert.Equal(0, await incomplete.ReceiveAsync(new byte[1], SocketFlags.None, deadline.Token));
        }
        using var proof = await channel.ReadAsync(false, deadline.Token);
        Assert.NotNull(proof);
        Assert.Equal(pin, proof.Pin);
        Assert.Null(proof.Ticket);
    }

    private static string NativeEndpoint()
    {
        Type native = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.MacNative", throwOnError: true)!;
        const BindingFlags methods = BindingFlags.NonPublic | BindingFlags.Static;
        uint uid = (uint)native.GetMethod("EffectiveUid", methods)!.Invoke(null, null)!;
        string home = (string)native.GetMethod("AccountHome", methods)!.Invoke(null, [uid])!;
        return Path.Combine(home, "Library", "Application Support", "WaveLabMCP", "b1", "identity.sock");
    }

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
        string ordinaryFile = Path.GetTempFileName();
        try
        {
            Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
                native.GetMethod("ReadNode", methods)!.Invoke(null, [Path.Combine(ordinaryFile, "not-a-directory")])).InnerException);
        }
        finally
        {
            File.Delete(ordinaryFile);
        }
    }
}
