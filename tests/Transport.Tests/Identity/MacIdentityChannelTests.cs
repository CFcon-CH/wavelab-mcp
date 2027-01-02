using System.Net.Sockets;
using System.Reflection;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

[Collection("WaveLab B1 OS endpoint")]
public sealed class MacIdentityChannelTests
{
    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue)]
    public void DefaultAuditSessionIsRefusedEvenWithAnOtherwiseValidIdentity(uint session)
    {
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
            IdentityPolicy("RequireAuditSession").Invoke(null, [session])).InnerException);
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("long")]
    public void InvalidHomeNeverGetsAnAlternateEndpoint(string fixture)
    {
        string home = fixture == "long" ? Path.Combine(Path.GetTempPath(), new string('x', 104)) : "relative";
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
            IdentityPolicy("ResolveEndpoint").Invoke(null, [home])).InnerException);
    }

    [Theory]
    [InlineData(6u, 501u, 448u, true)]
    [InlineData(2u, 502u, 448u, true)]
    [InlineData(2u, 501u, 449u, true)]
    [InlineData(2u, 501u, 466u, false)]
    public void DirectoryPolicyRejectsUnsafeNativeMetadata(uint kind, uint owner, uint mode, bool endpointDirectory)
    {
        var method = IdentityPolicy("RequirePrivateDirectory");
        var info = Activator.CreateInstance(method.GetParameters()[0].ParameterType)!;
        var type = info.GetType();
        type.GetField("Kind")!.SetValue(info, kind);
        type.GetField("Owner")!.SetValue(info, owner);
        type.GetField("Mode")!.SetValue(info, mode);
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
            method.Invoke(null, [info, 501u, endpointDirectory])).InnerException);
    }

    [Fact]
    public void SocketOfAnotherAccountIsRefusedEvenWithTheCorrectNodeKind()
    {
        var method = IdentityPolicy("RequireOwnedSocket");
        var info = Activator.CreateInstance(method.GetParameters()[0].ParameterType)!;
        var type = info.GetType();
        type.GetField("Kind")!.SetValue(info, 6u);
        type.GetField("Owner")!.SetValue(info, 502u);
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
            method.Invoke(null, [info, 501u])).InnerException);
    }

    [Theory]
    [InlineData(502u, 10u, false)]
    [InlineData(501u, 11u, false)]
    [InlineData(501u, 10u, true)]
    public void ChangedPeerSnapshotCannotIssueOrAcceptProof(uint firstUid, uint lastSession, bool changedToken)
    {
        byte[] first = new byte[32];
        byte[] last = new byte[32];
        if (changedToken)
            last[0] = 1;
        Assert.IsType<UnauthorizedAccessException>(Assert.Throws<TargetInvocationException>(() =>
            IdentityPolicy("VerifyPeerSnapshots").Invoke(null, [501u, 10u, (firstUid, 10u, first), (501u, lastSession, last)])).InnerException);
    }

    private static MethodInfo IdentityPolicy(string name)
    {
        Type type = typeof(TicketStore).Assembly.GetType("WaveLab.Mcp.Transport.Identity.MacIdentityChannel", throwOnError: true)!;
        return Assert.IsType<MethodInfo>(type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static), exactMatch: false);
    }

    [Fact]
    public async Task NativeSocketAccessDenialHasTheCredentialRefusalClassification()
    {
        Func<ValueTask> dial = () => throw new SocketException((int)SocketError.AccessDenied);
        var pending = Assert.IsType<ValueTask>(IdentityPolicy("ConnectLocalAsync").Invoke(null, [dial]));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => pending.AsTask());
    }

    [Fact]
    public void FailedLocalListenerSetupClosesItsSocket()
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        using var handle = socket.SafeHandle;
        Func<Socket, IAsyncDisposable> bind = _ => throw new IOException("Fixture bind refused");
        Assert.IsType<IOException>(Assert.Throws<TargetInvocationException>(() =>
            IdentityPolicy("TransferListener").Invoke(null, [socket, bind])).InnerException);
        Assert.True(handle.IsClosed);
    }

    [Fact]
    public void UnavailableNativePeerCredentialsRefuseLocalIssuance()
    {
        Func<bool> identify = () => throw new UnauthorizedAccessException("Fixture peer credentials unavailable");
        var method = typeof(LocalIdentityChannel).GetMethod("TryAuthorizeRequest", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        Assert.False(Assert.IsType<bool>(method.Invoke(null, [identify, (byte)1])));
    }

    [Theory]
    [InlineData(false, 1, false)]
    [InlineData(true, 2, false)]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, true)]
    public void IssuerRequiresBothARecognizedPeerAndAValidRequest(bool verified, byte kind, bool expected)
    {
        var method = typeof(LocalIdentityChannel).GetMethod("TryAuthorizeRequest", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        Assert.Equal(expected, Assert.IsType<bool>(method.Invoke(null, [(Func<bool>)(() => verified), kind])));
    }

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

    [Fact]
    public async Task IssuerRefusesAnInvalidRequestWithoutSendingProof()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var store = new TicketStore(TimeProvider.System);
        var channel = new MacIdentityChannel();
        await using var issuer = await channel.OpenIssuerAsync(new byte[32], store, deadline.Token);
        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await client.ConnectAsync(new UnixDomainSocketEndPoint(NativeEndpoint()), deadline.Token);
        using var wire = new NetworkStream(client);
        await wire.WriteAsync(new byte[] { 2 }, deadline.Token);
        byte[] response = new byte[1];
        await wire.ReadExactlyAsync(response, deadline.Token);
        Assert.Equal(0, response[0]);
        Assert.Equal(0, await wire.ReadAsync(response, deadline.Token));
    }

    [Fact]
    public async Task TruncatedProofOnAConnectedLocalSocketDoesNotReturnATicket()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var store = new TicketStore(TimeProvider.System);
        var channel = new MacIdentityChannel();
        IAsyncDisposable preparing = await channel.OpenIssuerAsync(new byte[32], store, deadline.Token);
        await preparing.DisposeAsync();
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(NativeEndpoint()));
        listener.Listen(1);
        Task<LocalIdentityProof?> reading = channel.ReadAsync(true, deadline.Token).AsTask();
        using Socket peer = await listener.AcceptAsync(deadline.Token);
        using var wire = new NetworkStream(peer);
        byte[] request = new byte[1];
        await wire.ReadExactlyAsync(request, deadline.Token);
        Assert.Equal(1, request[0]);
        await wire.WriteAsync(new byte[] { 1 }, deadline.Token);
        peer.Shutdown(SocketShutdown.Send);
        await Assert.ThrowsAsync<EndOfStreamException>(() => reading);
    }

    [Fact]
    public async Task MissingEndpointDirectoryDoesNotYieldLocalIdentity()
    {
        // Only the disposable hosted account may have its endpoint directory moved by this test.
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted")
            return;

        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "WaveLabMCP", "b1");
        string saved = directory + "-" + Guid.NewGuid().ToString("N");
        bool existed = Directory.Exists(directory);
        if (existed)
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
            Directory.Move(directory, saved);
        }
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            Assert.Null(await new MacIdentityChannel().ReadAsync(true, deadline.Token));
            Assert.False(Directory.Exists(directory));
        }
        finally
        {
            if (existed)
                Directory.Move(saved, directory);
        }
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
