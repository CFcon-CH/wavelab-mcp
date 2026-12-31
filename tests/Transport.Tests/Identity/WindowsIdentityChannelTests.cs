using System.IO.Pipes;
using System.Reflection;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

[Collection("WaveLab B1 OS endpoint")]
public sealed class WindowsIdentityChannelTests
{
    [Fact]
    public async Task AlreadyCancelledIssuerDoesNotKeepItsPipeInstance()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var channel = new WindowsIdentityChannel();
        using var store = new TicketStore(TimeProvider.System);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        IAsyncDisposable issuer = await channel.OpenIssuerAsync(new byte[32], store, stopped.Token);
        await issuer.DisposeAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.Null(await channel.ReadAsync(false, deadline.Token));
    }

    [Fact]
    public async Task TwoLocalPipesProveTheCurrentLogonBeforeIssuingATicket()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Type? type = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.WindowsIdentityChannel");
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
    public async Task PipeHandlesRejectDifferentLogonAndDoNotCreateSecondInstances()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Type native = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.WindowsNative", throwOnError: true)!;
        const BindingFlags methods = BindingFlags.NonPublic | BindingFlags.Static;
        var current = native.GetMethod("CurrentIdentity", methods)!;
        var (_, logon) = ((string, string))current.Invoke(null, null)!;
        var server = native.GetMethod("OpenServer", methods)!;
        var client = native.GetMethod("OpenClientAsync", methods)!;
        string name = $@"\\.\pipe\WaveLabMCP.B1.Test.{Guid.NewGuid():N}";
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(
            () => server.Invoke(null, [name, "invalid-sid"])).InnerException);
        using (var refused = Assert.IsType<NamedPipeServerStream>(server.Invoke(null, [name, "AN"])))
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await Dial(limit.Token));

        using var listener = Assert.IsType<NamedPipeServerStream>(server.Invoke(null, [name, logon]));
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(
            () => server.Invoke(null, [name, logon])).InnerException);
        using var held = await Dial(limit.Token);
        Assert.NotNull(held);
        await listener.WaitForConnectionAsync(limit.Token);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Dial(deadline.Token));

        ValueTask<NamedPipeClientStream?> Dial(CancellationToken token) =>
            (ValueTask<NamedPipeClientStream?>)client.Invoke(null, [name, token])!;
    }
}
