using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.TestDoubles.Fakes;
using WaveLab.Mcp.Transport.Client;
using WaveLab.Mcp.Transport.Listener;
using WaveLab.Mcp.Transport.Tests.Client;

namespace WaveLab.Mcp.Transport.Tests.Listener;

[Collection("WaveLab B1 OS endpoint")]
public sealed class BridgeListenerTests
{
    [Fact]
    public async Task RealDialReportsNoListenerAndDoesNotReadProof()
    {
        Assert.DoesNotContain(SocketEvidence.Listeners(), endpoint => endpoint.Port == BridgeListener.Port);
        var client = new BridgeClient(new TransportFixture(), TimeProvider.System);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var (connection, failure) = await client.ConnectOnceAsync(limit.Token);
        Assert.Null(connection);
        Assert.Equal(ConnectionErrors.BeforeFirstOrder(ConnectionFinding.NoListener), failure);
    }

    [Fact]
    public async Task BothEntryPointsReturnTheOwnershipRefusalBeforeOpeningIdentity()
    {
        using var slot = new SemaphoreSlim(0);
        var ownership = new FakeSessionOwnership(slot);
        ValueTask<BridgeMessage> Dispatch(Guid _, BridgeMessage __, CancellationToken ___) =>
            throw new InvalidOperationException("Unexpected dispatch");
        var fixture = new TransportFixture();
        Assert.Equal(ErrorCode.SessionInUse, await BridgeListener.ServeAsync(ownership, Dispatch, TimeProvider.System, CancellationToken.None));
        Assert.Equal(ErrorCode.SessionInUse, await StartSynthetic(ownership, fixture, Dispatch, CancellationToken.None));
        Assert.False(fixture.Ready.IsCompleted);
    }

    [Fact]
    public void DisposingReservationTwiceReleasesOwnershipOnlyOnce()
    {
        using var slot = new SemaphoreSlim(1, 1);
        var (listener, failure) = BridgeListener.Reserve(new FakeSessionOwnership(slot));
        Assert.Null(failure);
        using var held = Assert.IsType<BridgeListener>(listener);
        held.Dispose();
        held.Dispose();
        Assert.Equal(1, slot.CurrentCount);
    }

    [Fact]
    public async Task CancelledStartupReleasesItsReservationWithoutWaitingForPeer()
    {
        using var slot = new SemaphoreSlim(1);
        using var stop = new CancellationTokenSource();
        var ownership = new FakeSessionOwnership(slot);
        var fixture = new TransportFixture(stop.Cancel);
        var result = await StartSynthetic(ownership, fixture,
            (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"), stop.Token).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(result);
        Assert.False(ownership.IsHeld);
    }

    [Fact]
    public async Task IncompleteHandshakeDoesNotStopTheListener()
    {
        using var slot = new SemaphoreSlim(1);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var fixture = new TransportFixture();
        Task<ErrorCode?> serving = StartSynthetic(new FakeSessionOwnership(slot), fixture,
            (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"), limit.Token);
        try
        {
            await fixture.Ready.WaitAsync(limit.Token);
            using (var incomplete = new TcpClient(AddressFamily.InterNetwork))
            {
                await incomplete.ConnectAsync(IPAddress.Loopback, BridgeListener.Port, limit.Token);
                using NetworkStream wire = incomplete.GetStream();
                incomplete.Client.Shutdown(SocketShutdown.Send);
                Assert.Equal(0, await wire.ReadAsync(new byte[1], limit.Token));
            }
            var (connection, failure) = await new BridgeClient(fixture, TimeProvider.System).ConnectOnceAsync(limit.Token);
            using var connected = Assert.IsType<ClientConnection>(connection);
            Assert.Null(failure);
        }
        finally
        {
            await limit.CancelAsync();
            Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public async Task ListenerResumesAdmissionWhenOneOfSixteenSessionsCloses()
    {
        using var slot = new SemaphoreSlim(1);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var fixture = new TransportFixture();
        var adapter = new BridgeClient(fixture, TimeProvider.System);
        Task<ErrorCode?> serving = StartSynthetic(new FakeSessionOwnership(slot), fixture,
            (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"), limit.Token);
        var connections = new List<ClientConnection>();
        try
        {
            await fixture.Ready.WaitAsync(limit.Token);
            for (int i = 0; i < 16; i++)
            {
                var (connection, failure) = await adapter.ConnectOnceAsync(limit.Token);
                Assert.Null(failure);
                connections.Add(Assert.IsType<ClientConnection>(connection));
            }
            connections[0].Dispose();
            var (next, nextFailure) = await adapter.ConnectOnceAsync(limit.Token);
            Assert.Null(nextFailure);
            using var replacement = Assert.IsType<ClientConnection>(next);
            Assert.DoesNotContain(connections, previous => previous.Id == replacement.Id);
        }
        finally
        {
            foreach (var connection in connections)
                connection.Dispose();
            await limit.CancelAsync();
            Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public void ReservationHoldsOnlyIpv4LoopbackUntilDisposed()
    {
        using var slot = new SemaphoreSlim(1);
        var ownership = new ReadbackOwnership(new FakeSessionOwnership(slot));
        (IDisposable? socket, ErrorCode? failure) = Reserve(ownership);
        using (Assert.IsType<IDisposable>(socket, exactMatch: false))
        {
            Assert.Null(failure);
            Assert.True(ownership.IsHeld);
            Assert.Contains(new IPEndPoint(IPAddress.Loopback, 7730), SocketEvidence.Listeners());
            Assert.All(SocketEvidence.Listeners().Where(end => end.Port == 7730),
                end => Assert.Equal(IPAddress.Loopback, end.Address));
        }
        Assert.False(ownership.IsHeld);
        Assert.DoesNotContain(SocketEvidence.Listeners(), endpoint => endpoint.Port == 7730);
    }

    [Fact]
    public async Task OccupiedPortReportsCollisionWithoutReplacingItsListener()
    {
        using var occupied = new TcpListener(IPAddress.Loopback, 7730);
        occupied.ExclusiveAddressUse = true;
        occupied.Start();
        using var slot = new SemaphoreSlim(1);
        var ownership = new FakeSessionOwnership(slot);
        Assert.Equal((null, ErrorCode.PortInUse), Reserve(ownership));
        Assert.False(ownership.IsHeld);
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, 7730, budget.Token);
        using TcpClient sameListener = await occupied.AcceptTcpClientAsync(budget.Token);
        Assert.True(sameListener.Connected);
        client.Client.Shutdown(SocketShutdown.Send);
        Assert.Equal(0, await sameListener.GetStream().ReadAsync(new byte[1], budget.Token));
    }

    [Fact]
    public void OwnershipRefusalDoesNotBindThePort()
    {
        using var slot = new SemaphoreSlim(0);
        var ownership = new FakeSessionOwnership(slot);
        Assert.Equal((null, ErrorCode.SessionInUse), Reserve(ownership));
        Assert.DoesNotContain(SocketEvidence.Listeners(), endpoint => endpoint.Port == 7730);
    }

    [Fact]
    public async Task UnsupportedPlatformCannotActivateAdmission()
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            return;
        using var slot = new SemaphoreSlim(1);
        var ownership = new FakeSessionOwnership(slot);
        ErrorCode? failure = await BridgeListener.ServeAsync(ownership,
            (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"), TimeProvider.System, CancellationToken.None);
        Assert.Equal(ErrorCode.InstallationUnproven, failure);
        Assert.False(ownership.IsHeld);
        Assert.DoesNotContain(SocketEvidence.Listeners(), endpoint => endpoint.Port == 7730);
        Assert.Throws<PlatformNotSupportedException>(() => new BridgeClient(TimeProvider.System));
    }

    [Fact]
    public async Task AuthorizedConnectionsReachDispatchAndGetFreshIdentifiers()
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var slot = new SemaphoreSlim(1);
        var ownership = new FakeSessionOwnership(slot);
        int dispatches = 0;
        ValueTask<BridgeMessage> Dispatch(Guid _, BridgeMessage message, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var order = Assert.IsType<OrderRequest>(message);
            Interlocked.Increment(ref dispatches);
            return ValueTask.FromResult<BridgeMessage>(new OrderCompleted(order.CorrelationId, order.Arguments));
        }
        bool native = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        var fixture = new TransportFixture();
        var serving = native ? BridgeListener.ServeAsync(ownership, Dispatch, TimeProvider.System, budget.Token)
            : StartSynthetic(ownership, fixture, Dispatch, budget.Token);
        try
        {
            if (!native)
                await fixture.Ready.WaitAsync(budget.Token);
            var adapter = native ? new BridgeClient(TimeProvider.System) : new BridgeClient(fixture, TimeProvider.System);
            var identities = new HashSet<Guid>();
            for (int i = 0; i < 10; i++)
            {
                var result = await adapter.ConnectSeriesAsync(budget.Token);
                Assert.NotNull(result);
                (ClientConnection? connection, ConnectionFailure? failure) = result.Value;
                using var connected = Assert.IsType<ClientConnection>(connection);
                Assert.Null(failure);
                Assert.True(identities.Add(connected.Id));
                var order = new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "synthetic", JsonSerializer.SerializeToElement(i));
                Assert.Equal(i, Assert.IsType<OrderCompleted>(await connected.SendOrderAsync(order, budget.Token)).Data.GetInt32());
            }
            Assert.Equal(10, dispatches);
        }
        finally
        {
            await budget.CancelAsync();
            Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        Assert.False(ownership.IsHeld);
    }

    private static Task<ErrorCode?> StartSynthetic(ISessionOwnership ownership, TransportFixture fixture,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, CancellationToken token)
    {
        var start = typeof(BridgeListener).GetMethod("ServeWithLocalIdentityAsync", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(start);
        return (Task<ErrorCode?>)start.Invoke(null,
            [ownership, fixture, (Func<X509Certificate2>)TransportFixture.Certificate, dispatch, TimeProvider.System, token])!;
    }

    private static (IDisposable?, ErrorCode?) Reserve(ISessionOwnership ownership) => BridgeListener.Reserve(ownership);

    private sealed class ReadbackOwnership(ISessionOwnership inner) : ISessionOwnership
    {
        public bool IsHeld => inner.IsHeld;
        public ErrorCode? Acquire()
        {
            Assert.DoesNotContain(SocketEvidence.Listeners(), endpoint => endpoint.Port == 7730);
            return inner.Acquire();
        }
        public void Dispose() => inner.Dispose();
    }
}
