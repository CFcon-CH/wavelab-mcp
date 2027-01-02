using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;
using WaveLab.Mcp.Transport.Client;
using WaveLab.Mcp.Transport.Identity;
using WaveLab.Mcp.Transport.Listener;
using WaveLab.Mcp.Transport.Tests.Client;
using WaveLab.Mcp.Transport.Wire;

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
        Assert.Equal(ErrorCode.SessionInUse, await BridgeListener.ServeAsync(ownership, Dispatch, new(_ => { }, _ => { }), TimeProvider.System, CancellationToken.None));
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
        var began = new ConcurrentQueue<Guid>();
        var ended = new ConcurrentQueue<Guid>();
        Guid admitted;
        Task<ErrorCode?> serving = StartSynthetic(new FakeSessionOwnership(slot), fixture,
            (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"), limit.Token, reports: new(began.Enqueue, ended.Enqueue));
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
            admitted = connected.Id;
        }
        finally
        {
            await limit.CancelAsync();
            Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        Assert.Equal([admitted], began);
        Assert.Equal([admitted], ended);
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
            (_, _, _) => throw new InvalidOperationException("Unexpected dispatch"), new(_ => { }, _ => { }), TimeProvider.System, CancellationToken.None);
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
        var began = new ConcurrentQueue<Guid>();
        var ended = new ConcurrentQueue<Guid>();
        var reports = new ConnectionReports(began.Enqueue, ended.Enqueue);
        var identities = new HashSet<Guid>();
        ValueTask<BridgeMessage> Dispatch(Guid connection, BridgeMessage message, CancellationToken token)
        {
            Assert.Contains(connection, began);
            token.ThrowIfCancellationRequested();
            var order = Assert.IsType<OrderRequest>(message);
            Interlocked.Increment(ref dispatches);
            return ValueTask.FromResult<BridgeMessage>(new OrderCompleted(order.CorrelationId, order.Arguments));
        }
        bool native = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        var fixture = new TransportFixture();
        var serving = native ? BridgeListener.ServeAsync(ownership, Dispatch, reports, TimeProvider.System, budget.Token)
            : StartSynthetic(ownership, fixture, Dispatch, budget.Token, reports: reports);
        try
        {
            if (!native)
                await fixture.Ready.WaitAsync(budget.Token);
            var adapter = native ? new BridgeClient(TimeProvider.System) : new BridgeClient(fixture, TimeProvider.System);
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
        Assert.Equal(identities.Order(), began.Order());
        Assert.Equal(identities.Order(), ended.Order());
    }

    [Fact]
    public async Task AVanishedClientIsReportedWhileItsOrderIsStillRunning()
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var slot = new SemaphoreSlim(1);
        var fixture = new TransportFixture();
        var running = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gone = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async ValueTask<BridgeMessage> Dispatch(Guid connection, BridgeMessage message, CancellationToken token)
        {
            running.SetResult(connection);
            await release.Task;
            finished.SetResult(token.IsCancellationRequested);
            return new OrderFailed(Assert.IsType<OrderRequest>(message).CorrelationId, ErrorCode.NotDispatched);
        }
        var serving = StartSynthetic(new FakeSessionOwnership(slot), fixture, Dispatch, budget.Token, reports: new(_ => { }, gone.SetResult));
        try
        {
            await fixture.Ready.WaitAsync(budget.Token);
            var (connection, _) = await new BridgeClient(fixture, TimeProvider.System).ConnectOnceAsync(budget.Token);
            using var client = Assert.IsType<ClientConnection>(connection);
            var sent = client.SendOrderAsync(new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "synthetic",
                JsonSerializer.SerializeToElement(1)), budget.Token);
            Assert.Equal(client.Id, await running.Task.WaitAsync(budget.Token));
            Assert.False(gone.Task.IsCompleted);
            client.Dispose();
            Assert.Equal(client.Id, await gone.Task.WaitAsync(budget.Token));
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.IsType<OrderFailed>(await sent).Code);
            release.SetResult();
            Assert.False(await finished.Task.WaitAsync(budget.Token));
        }
        finally
        {
            release.TrySetResult();
            await budget.CancelAsync();
            Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerStillReachesTheClientWhenTheBridgeStops(bool answeredBeforeTheStop)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        using var slot = new SemaphoreSlim(1);
        var fixture = new TransportFixture();
        async ValueTask<BridgeMessage> Dispatch(Guid _, BridgeMessage message, CancellationToken token)
        {
            await stop.CancelAsync();
            if (!answeredBeforeTheStop)
                await Task.Delay(TimeSpan.FromMilliseconds(200), CancellationToken.None);
            return new OrderFailed(Assert.IsType<OrderRequest>(message).CorrelationId, ErrorCode.NotDispatched);
        }
        var serving = StartSynthetic(new FakeSessionOwnership(slot), fixture, Dispatch, stop.Token);
        await fixture.Ready.WaitAsync(budget.Token);
        var (connection, _) = await new BridgeClient(fixture, TimeProvider.System).ConnectOnceAsync(budget.Token);
        using var client = Assert.IsType<ClientConnection>(connection);
        var order = new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "synthetic", JsonSerializer.SerializeToElement(1));
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.NotDispatched), await client.SendOrderAsync(order, budget.Token));
        Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARequestThatNeverFinishesCannotHoldUpTheStop(bool clientVanished)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        using var slot = new SemaphoreSlim(1);
        var fixture = new TransportFixture();
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<BridgeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gone = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        ValueTask<BridgeMessage> Dispatch(Guid connection, BridgeMessage message, CancellationToken token)
        {
            running.SetResult();
            return new ValueTask<BridgeMessage>(never.Task);
        }
        var serving = StartSynthetic(new FakeSessionOwnership(slot), fixture, Dispatch, stop.Token, reports: new(_ => { }, gone.SetResult));
        try
        {
            await fixture.Ready.WaitAsync(budget.Token);
            var (connection, _) = await new BridgeClient(fixture, TimeProvider.System).ConnectOnceAsync(budget.Token);
            using var client = Assert.IsType<ClientConnection>(connection);
            var sent = client.SendOrderAsync(new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "synthetic",
                JsonSerializer.SerializeToElement(1)), budget.Token);
            await running.Task.WaitAsync(budget.Token);
            if (clientVanished)
            {
                client.Dispose();
                await gone.Task.WaitAsync(budget.Token);
            }
            await stop.CancelAsync();
            Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(client.Id, await gone.Task.WaitAsync(budget.Token));
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.IsType<OrderFailed>(await sent).Code);
        }
        finally
        {
            never.TrySetResult(new Hello());
        }
    }

    [Theory]
    [InlineData(SocketError.ConnectionReset)]


    [InlineData(SocketError.ConnectionAborted)]
    public async Task AcceptContinuesAfterAPendingPeerIsLost(SocketError error)
    {
        using var expected = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        int attempts = 0;
        ValueTask<Socket> Accept(CancellationToken _) => ++attempts == 1
            ? ValueTask.FromException<Socket>(new SocketException((int)error)) : ValueTask.FromResult(expected);
        Assert.Same(expected, await ObserveAccept(Accept));
        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInvalidListeningSocketIsNotRetried(bool stopping)
    {
        SocketException error = await Assert.ThrowsAsync<SocketException>(async () => await ObserveAccept(_ =>
            ValueTask.FromException<Socket>(new SocketException((int)SocketError.NotSocket)), new CancellationToken(stopping)));
        Assert.Equal(SocketError.NotSocket, error.SocketErrorCode);
    }

    [Fact]
    public async Task AnAcceptAbortedByTheStopCountsAsCancelled()
    {
        using var stop = new CancellationTokenSource();
        int attempts = 0;
        ValueTask<Socket> Accept(CancellationToken _)
        {
            if (++attempts > 1)
                throw new InvalidOperationException("Unexpected retry");
            stop.Cancel();
            return ValueTask.FromException<Socket>(new SocketException((int)SocketError.OperationAborted));
        }
        var cancelled = await Assert.ThrowsAsync<OperationCanceledException>(async () => await ObserveAccept(Accept, stop.Token));
        Assert.Equal(stop.Token, cancelled.CancellationToken);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task AnAcceptAbortedWithoutAStopIsReportedAndNotRetried()
    {
        using var stop = new CancellationTokenSource();
        int attempts = 0;
        ValueTask<Socket> Accept(CancellationToken _) => ValueTask.FromException<Socket>(++attempts == 1
            ? new SocketException((int)SocketError.OperationAborted) : new InvalidOperationException("Unexpected retry"));
        var error = await Assert.ThrowsAsync<SocketException>(async () => await ObserveAccept(Accept, stop.Token));
        Assert.Equal(SocketError.OperationAborted, error.SocketErrorCode);
        Assert.Equal(1, attempts);
    }

    private static ValueTask<Socket> ObserveAccept(Func<CancellationToken, ValueTask<Socket>> accept, CancellationToken token = default) =>
        (ValueTask<Socket>)typeof(BridgeListener).GetMethod("AcceptPeerAsync", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [accept, token])!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidMessageClosesOnlyItsOwnAdmittedConnection(bool oversized)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var slot = new SemaphoreSlim(1);
        var fixture = new TransportFixture();
        var platform = new FakePlatform(TimeProvider.System);
        Task<ErrorCode?> serving = StartSynthetic(new FakeSessionOwnership(slot), fixture, PlatformDispatcher(platform), budget.Token);
        try
        {
            await fixture.Ready.WaitAsync(budget.Token);
            var (other, failure) = await new BridgeClient(fixture, TimeProvider.System).ConnectOnceAsync(budget.Token);
            using var healthy = Assert.IsType<ClientConnection>(other);
            Assert.Null(failure);
            using var proof = Assert.IsType<LocalIdentityProof>(await fixture.ReadAsync(true, budget.Token));
            using var tcp = new TcpClient(AddressFamily.InterNetwork);
            using SslStream admitted = await OpenPinnedAsync(tcp, proof.Pin, budget.Token);
            var (id, refusal) = await TransportHandshake.JoinAsync(admitted, Assert.IsType<byte[]>(proof.Ticket), budget.Token);
            Assert.NotNull(id);
            Assert.Null(refusal);
            if (oversized)
            {
                byte[] header = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(header, BridgeProtocol.MaxMessageBytes + 1);
                await admitted.WriteAsync(header, budget.Token);
            }
            else
            {
                await TransportFrame.WriteAsync(admitted, "{\"type\":\"unknown\",\"protocol_version\":2}"u8.ToArray(), budget.Token);
            }
            Assert.Equal(0, await admitted.ReadAsync(new byte[1], budget.Token));
            Assert.Equal(0, platform.Calls);
            var order = new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "synthetic", JsonSerializer.SerializeToElement(42));
            Assert.IsType<OrderCompleted>(await healthy.SendOrderAsync(order, budget.Token));
            Assert.Equal(1, platform.Executions);
            Assert.Equal(0, platform.Activations);
        }
        finally
        {
            await budget.CancelAsync();
            Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    private static async Task<SslStream> OpenPinnedAsync(TcpClient client, byte[] pin, CancellationToken token)
    {
        await client.ConnectAsync(IPAddress.Loopback, BridgeListener.Port, token);
        var (tls, _) = await PinnedTls.ConnectAsync(client.GetStream(), pin, token);
        return Assert.IsType<SslStream>(tls);
    }

    [Theory]
    [InlineData("success", null)]
    [InlineData("wrong", ConnectionFinding.CredentialRejected)]
    [InlineData("expired", ConnectionFinding.CredentialRejected)]
    [InlineData("replayed", ConnectionFinding.CredentialRejected)]
    [InlineData("version", ConnectionFinding.VersionMismatch)]
    [InlineData("foreign", ConnectionFinding.ForeignListener)]
    [InlineData("denied", ConnectionFinding.CredentialRejected)]
    [InlineData("unavailable", ConnectionFinding.ClosedEarly)]
    public async Task AdmissionOutputsDoNotExposeTheTicket(string scenario, ConnectionFinding? expected)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var slot = new SemaphoreSlim(1);
        using var stdout = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        var clock = new ManualClock();
        var fixture = new TransportFixture();
        var platform = new FakePlatform(clock);
        var outputs = new List<string>();
        var markers = new List<byte[]>();
        var oldOut = Console.Out;
        var oldError = Console.Error;
        Console.SetOut(stdout);
        Console.SetError(stderr);
        Exception? error;
        try
        {
            var serving = StartSynthetic(new FakeSessionOwnership(slot), fixture, PlatformDispatcher(platform), budget.Token, clock);
            try
            {
                await fixture.Ready.WaitAsync(budget.Token);
                using var proof = Assert.IsType<LocalIdentityProof>(await fixture.ReadAsync(true, budget.Token));
                byte[] original = Assert.IsType<byte[]>(proof.Ticket);
                byte[] supplied = (byte[])original.Clone();
                if (scenario == "wrong")
                    supplied[0] ^= 1;
                markers.Add((byte[])original.Clone());
                markers.Add(supplied);
                byte[] pin = (byte[])proof.Pin.Clone();
                if (scenario == "foreign")
                    pin[0] ^= 1;
                var client = new BridgeClient(new AdmissionProof(pin, supplied, scenario), clock);
                if (scenario == "expired")
                    clock.Advance(ReconnectPolicy.AttemptLimit);
                if (scenario == "replayed")
                    await CheckAdmissionAsync(client, null, false, outputs, budget.Token);
                if (scenario == "version")
                    outputs.Add(await ExchangeWrongVersionAsync(pin, supplied, budget.Token));
                else
                    await CheckAdmissionAsync(client, expected, scenario == "success", outputs, budget.Token);
                Assert.Equal(scenario == "success" ? 1 : 0, platform.Calls);
                Assert.Equal(0, platform.Activations);
            }
            finally
            {
                await budget.CancelAsync();
                Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            error = null;
        }
        catch (Exception failure)
        {
            error = failure;
        }
        finally
        {
            Console.SetOut(oldOut);
            Console.SetError(oldError);
        }

        var surfaces = new (string Name, string Text)[]
        {
            ("results", string.Join('\n', outputs)), ("exceptions", error?.ToString() ?? ""),
            ("stdout", stdout.ToString()), ("stderr", stderr.ToString()), ("arguments", Environment.CommandLine),
            ("environment", string.Join('\n', Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                .Select(entry => $"{entry.Key}={entry.Value}"))),
        };
        foreach (byte[] ticket in markers)
        {
            string hex = Convert.ToHexString(ticket);
            string base64 = Convert.ToBase64String(ticket);
            bool ContainsTicket(string text) => text.Contains(hex, StringComparison.OrdinalIgnoreCase) || text.Contains(base64, StringComparison.Ordinal);
            Assert.True(ContainsTicket($"control={hex.ToLowerInvariant()}"));
            Assert.True(ContainsTicket($"control={base64}"));
            foreach (var (name, text) in surfaces)
                Assert.False(ContainsTicket(text), $"Ticket reached {name}.");
            CryptographicOperations.ZeroMemory(ticket);
        }
        Assert.Null(error);
    }

    private static async Task<string> ExchangeWrongVersionAsync(byte[] pin, byte[] ticket, CancellationToken token)
    {
        using var tcp = new TcpClient(AddressFamily.InterNetwork);
        using SslStream tls = await OpenPinnedAsync(tcp, pin, token);
        await tls.WriteAsync(ticket, token);
        byte[] admitted = new byte[1];
        await tls.ReadExactlyAsync(admitted, token);
        Assert.Equal(1, admitted[0]);
        await TransportFrame.WriteAsync(tls, "{\"type\":\"hello\",\"protocol_version\":0}"u8.ToArray(), token);
        byte[] response = await TransportFrame.ReadAsync(tls, token);
        Assert.Equal(new Refused(ErrorCode.ProtocolMismatch), BridgeMessageCodec.Decode(response).Message);
        Assert.Equal(0, await tls.ReadAsync(new byte[1], token));
        return Encoding.UTF8.GetString(response);
    }

    private static async Task CheckAdmissionAsync(BridgeClient client, ConnectionFinding? expected, bool dispatch,
        List<string> outputs, CancellationToken token)
    {
        var (connection, failure) = await client.ConnectOnceAsync(token);
        using var held = connection;
        outputs.Add(JsonSerializer.Serialize(new { Id = connection?.Id, failure }));
        if (expected is { } finding)
        {
            Assert.Null(held);
            Assert.Equal(ConnectionErrors.BeforeFirstOrder(finding), failure);
            return;
        }
        Assert.NotNull(held);
        Assert.Null(failure);
        if (dispatch)
        {
            var order = new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "synthetic", JsonSerializer.SerializeToElement(7));
            var result = Assert.IsType<OrderCompleted>(await held.SendOrderAsync(order, token));
            outputs.Add(JsonSerializer.Serialize(result));
        }
    }

    private sealed class AdmissionProof(byte[] pin, byte[] ticket, string scenario) : LocalIdentityChannel
    {
        public override ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken) => scenario switch
        {
            "denied" => throw new UnauthorizedAccessException("Synthetic OS refusal"),
            "unavailable" => ValueTask.FromResult<LocalIdentityProof?>(null),
            _ => ValueTask.FromResult<LocalIdentityProof?>(new(pin, requestTicket ? (byte[])ticket.Clone() : null)),
        };

        public override ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> PlatformDispatcher(FakePlatform platform) =>
        async (connection, message, token) =>
        {
            token.ThrowIfCancellationRequested();
            var order = Assert.IsType<OrderRequest>(message);
            await platform.ExecuteAsync(new Order(order.CorrelationId, order.OperationId, connection, 0, order.Capability,
                default(EffectClass), order.Arguments));
            return new OrderCompleted(order.CorrelationId, order.Arguments);
        };

    private static Task<ErrorCode?> StartSynthetic(ISessionOwnership ownership, TransportFixture fixture,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, CancellationToken token, TimeProvider? clock = null,
        ConnectionReports? reports = null)
    {
        var start = typeof(BridgeListener).GetMethod("ServeWithLocalIdentityAsync", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(start);
        return (Task<ErrorCode?>)start.Invoke(null,
            [ownership, fixture, (Func<X509Certificate2>)TransportFixture.Certificate, dispatch, reports ?? new(_ => { }, _ => { }), clock ?? TimeProvider.System, token])!;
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
