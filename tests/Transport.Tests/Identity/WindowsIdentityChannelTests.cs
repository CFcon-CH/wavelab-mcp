using System.IO.Pipes;
using System.Reflection;
using System.Security;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

[Collection("WaveLab B1 OS endpoint")]
public sealed class WindowsIdentityChannelTests
{
    [Fact]
    public void UnreadablePeerTokenIsRefusedWithoutFaultingTheIssuer()
    {
        var read = NativeMethod("ReadPeer");
        Assert.False((bool)read.Invoke(null, [(Func<bool>)(() => throw new SecurityException("Synthetic token refusal"))])!);
        Assert.True((bool)read.Invoke(null, [(Func<bool>)(() => true)])!);
    }

    [Fact]
    public async Task AClosedPendingPipeIsResetBeforeWaitingForAnotherPeer()
    {
        int waits = 0;
        int resets = 0;
        Task Wait(CancellationToken _) => ++waits == 1
            ? Task.FromException(new IOException("Synthetic stale connection", unchecked((int)0x800700E8))) : Task.CompletedTask;
        var type = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.WindowsIdentityChannel", throwOnError: true)!;
        var wait = type.GetMethod("WaitForPeerAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        await (Task)wait.Invoke(null, [(Func<CancellationToken, Task>)Wait, (Action)(() => resets++), CancellationToken.None])!;
        Assert.Equal(2, waits);
        Assert.Equal(1, resets);
    }

    [Fact]
    public async Task AnUnexpectedPipeWaitErrorEscapesWithoutResetting()
    {
        var expected = new IOException("Synthetic unexpected pipe error");
        var type = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.WindowsIdentityChannel", throwOnError: true)!;
        var wait = type.GetMethod("WaitForPeerAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        Func<CancellationToken, Task> receive = _ => Task.FromException(expected);
        Action reset = () => throw new InvalidOperationException("Unexpected reset");
        Assert.Same(expected, await Assert.ThrowsAsync<IOException>(() =>
            (Task)wait.Invoke(null, [receive, reset, CancellationToken.None])!));
    }

    [Fact]
    public async Task WindowsCanResetThePendingInstanceWithoutReleasingItsName()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var (_, logon) = ((string, string))NativeMethod("CurrentIdentity").Invoke(null, null)!;
        string name = $@"\\.\pipe\WaveLabMCP.B1.Test.{Guid.NewGuid():N}";
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var server = Assert.IsType<NamedPipeServerStream>(NativeMethod("OpenServer").Invoke(null, [name, logon]));
        ValueTask<NamedPipeClientStream?> Dial() =>
            (ValueTask<NamedPipeClientStream?>)NativeMethod("OpenClientAsync").Invoke(null, [name, budget.Token])!;
        using (var first = Assert.IsType<NamedPipeClientStream>(await Dial()))
            NativeMethod("ResetPendingPipe").Invoke(null, [server]);
        Task waiting = server.WaitForConnectionAsync(budget.Token);
        using var replacement = Assert.IsType<NamedPipeClientStream>(await Dial());
        await waiting;
        Assert.True(server.IsConnected);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(231, true)]
    public void OnlyBusyNativePipeOpenIsRetried(int error, bool retry)
    {
        Assert.Equal(retry, Assert.IsType<bool>(NativeMethod("ShouldRetryOpen").Invoke(null, [error])));
    }

    [Theory]
    [InlineData(true, 5, true)]
    [InlineData(false, 0, true)]
    [InlineData(false, 5, false)]
    public void NativeRestrictionResultRequiresSuccessWhenNotRestricted(bool restricted, int error, bool known)
    {
        Assert.Equal(known, Assert.IsType<bool>(NativeMethod("IsRestrictionKnown").Invoke(null, [restricted, error])));
    }

    [Fact]
    public void OnlyAnAlreadyDisconnectedInstanceCanIgnoreANativeResetFailure()
    {
        var check = NativeMethod("RequirePendingReset");
        check.Invoke(null, [true, 0]);
        check.Invoke(null, [false, 233]);
        Assert.IsType<IOException>(Assert.Throws<TargetInvocationException>(() => check.Invoke(null, [false, 6])).InnerException);
    }

    [Fact]
    public void UnexpectedNativePipeOpenErrorIsNotReportedAsMissing()
    {
        Assert.IsType<IOException>(Assert.Throws<TargetInvocationException>(() =>
            NativeMethod("ShouldRetryOpen").Invoke(null, [123])).InnerException);
    }

    [Fact]
    public void RejectedNativeHandleIsDisposedWhenTheManagedWrapperFails()
    {
        using var handle = new Microsoft.Win32.SafeHandles.SafePipeHandle(IntPtr.Zero, ownsHandle: false);
        Func<Microsoft.Win32.SafeHandles.SafePipeHandle, object> wrap = _ => throw new IOException("Fixture wrapper refused");
        Assert.IsType<IOException>(Assert.Throws<TargetInvocationException>(() =>
            NativeMethod("TransferPipeHandle").MakeGenericMethod(typeof(object)).Invoke(null, [handle, wrap])).InnerException);
        Assert.True(handle.IsClosed);
    }

    private static MethodInfo NativeMethod(string name)
    {
        Type native = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.WindowsNative", throwOnError: true)!;
        return Assert.IsType<MethodInfo>(native.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static), exactMatch: false);
    }

    [Fact]
    public async Task AnInterruptedPipeReadClearsThePartialTicketAndSendsNoAcknowledgement()
    {
        Type channel = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.WindowsIdentityChannel", throwOnError: true)!;
        var read = channel.GetMethod("ReadTicketProofAsync", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(read);
        using var truncated = new PartialTicket();
        var pending = Assert.IsType<ValueTask<LocalIdentityProof>>(read.Invoke(null, [truncated, new byte[32], CancellationToken.None]));
        await Assert.ThrowsAsync<EndOfStreamException>(() => pending.AsTask());
        Assert.Equal(32, truncated.Destination.Length);
        Assert.All(truncated.Destination.ToArray(), value => Assert.Equal(0, value));
        Assert.Equal(0, truncated.Length);
    }

    private sealed class PartialTicket : MemoryStream
    {
        public Memory<byte> Destination { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!Destination.IsEmpty)
                return ValueTask.FromResult(0);
            Destination = buffer;
            buffer.Span[0] = 42;
            return ValueTask.FromResult(1);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task IncompleteOrInvalidPipeRequestDoesNotReceiveProof(byte kind)
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var store = new TicketStore(TimeProvider.System);
        var channel = new WindowsIdentityChannel();
        var (_, logon) = ((string, string))NativeMethod("CurrentIdentity").Invoke(null, null)!;
        string name = $@"\\.\pipe\WaveLabMCP.B1.{logon}";
        await using var issuer = await channel.OpenIssuerAsync(new byte[32], store, deadline.Token);
        var dialing = (ValueTask<NamedPipeClientStream?>)NativeMethod("OpenClientAsync").Invoke(null, [name, deadline.Token])!;
        using var pipe = Assert.IsType<NamedPipeClientStream>(await dialing);
        byte[] request = new byte[17];
        request[0] = kind;
        System.Security.Cryptography.RandomNumberGenerator.Fill(request.AsSpan(1));
        await pipe.WriteAsync(request, deadline.Token);
        byte[] response = new byte[1];
        await pipe.ReadExactlyAsync(response, deadline.Token);
        Assert.Equal(0, response[0]);
        await pipe.WriteAsync(new byte[] { 1 }, deadline.Token);
    }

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
        var channel = Assert.IsType<LocalIdentityChannel>(Activator.CreateInstance(type), exactMatch: false);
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
