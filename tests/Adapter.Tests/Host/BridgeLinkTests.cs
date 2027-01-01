using System.Diagnostics;
using System.Text.Json;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Adapter.Tools;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Client;

namespace WaveLab.Mcp.Adapter.Tests.Host;

public sealed class BridgeLinkTests
{
    private static readonly string[] Tools = ["wavelab_status", "diagnostics"];

    [Fact]
    public async Task WithoutAListenerTheBridgeIsReportedAsNotRunning()
    {
        await using var client = TestClient.Start(TestBridge.CreateLonelyClient());
        await AssertFailureAsync(client, "bridge_not_running", "no_listener");
        await client.EndAsync();
        Assert.StartsWith("wavelab-mcp: bridge_not_running (NoListener)", client.Errors.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Peer.Foreign, "port_in_use", "foreign_listener", false)]
    [InlineData(Peer.WrongTicket, "client_not_authorized", "credential_rejected", false)]
    [InlineData(Peer.WrongVersion, "protocol_mismatch", "version_mismatch", false)]
    [InlineData(Peer.Silent, "disconnected", "silent_until_deadline", true)]
    [InlineData(Peer.ClosesEarly, "disconnected", "closed_early", true)]
    [InlineData(Peer.AnswersInvalid, "disconnected", "invalid_reply", true)]
    public async Task EveryFailedCheckKeepsItsOwnCode(Peer peer, string code, string reason, bool retrying)
    {
        await using var bridge = new TestBridge(peer);
        await using var client = TestClient.Start(bridge.CreateClient());
        await AssertFailureAsync(client, code, reason, retrying);
        Assert.Empty(bridge.Received);
    }

    [Fact]
    public Task ABridgeThatStartsAfterTheFirstSeriesIsFoundByTheNextCall() =>
        Task.WhenAll(AssertFindsALateBridgeAsync("tools/list"), AssertFindsALateBridgeAsync("wavelab_status"), AssertFindsALateBridgeAsync("diagnostics"));

    [Fact]
    public async Task ManyCallsStartOneSeriesAndWaitOnlyBrieflyForIt()
    {
        var failure = ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ForeignListener);
        int attempts = 0;
        bool ended = false;
        async Task<(ClientConnection?, ConnectionFailure?)> Connect(CancellationToken token)
        {
            // The first series ends at once, the second one stays in its first attempt and takes a while to stop.
            if (Interlocked.Increment(ref attempts) > 1)
            {
                await Task.Delay(Timeout.Infinite, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                await Task.Delay(300, CancellationToken.None);
                Volatile.Write(ref ended, true);
            }
            return (null, failure);
        }
        var link = new BridgeLink(Connect, TimeProvider.System, new ErrorLog(TextWriter.Null));
        await WaitUntilAsync(() => Volatile.Read(ref attempts) == 1);
        await Task.Delay(200);

        var taken = Stopwatch.StartNew();
        var calls = Enumerable.Range(0, 50).Select(_ => Task.Run(() =>
        {
            link.Renew();
            return link.AskAsync<StatusReport>((_, _) => throw new InvalidOperationException("There is no connection"));
        }));
        var results = await Task.WhenAll(calls);
        Assert.InRange(taken.Elapsed, TimeSpan.FromSeconds(1.9), TimeSpan.FromSeconds(4));
        Assert.All(results, result =>
        {
            Assert.Equal(failure, result.Failure);
            Assert.True(result.Retrying);
            Assert.InRange(result.Age, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(60));
        });
        await WaitUntilAsync(() => Volatile.Read(ref attempts) == 2);
        await Task.Delay(200);
        Assert.Equal(2, Volatile.Read(ref attempts));
        // A second series beside the running one would hide it from the end of the adapter.
        await link.DisposeAsync();
        Assert.True(Volatile.Read(ref ended));
    }

    [Fact]
    public async Task ABridgeThatNeedsLongerThanTheWaitIsSeenByALaterCall()
    {
        await using var bridge = new TestBridge();
        int attempts = 0;
        async Task<(ClientConnection?, ConnectionFailure?)> Connect(CancellationToken token)
        {
            // A wrong version ends the first series at once.
            if (Interlocked.Increment(ref attempts) == 1)
                return (null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.VersionMismatch));
            await Task.Delay(2500, token);
            return await bridge.CreateClient().ConnectOnceAsync(token);
        }
        var errors = new StringWriter();
        await using var link = new BridgeLink(Connect, TimeProvider.System, new ErrorLog(TextWriter.Synchronized(errors)));
        await WaitUntilAsync(() => errors.ToString().Length > 0);
        await Task.Delay(200);

        var taken = Stopwatch.StartNew();
        var early = await link.DiagnoseAsync();
        Assert.InRange(taken.Elapsed, TimeSpan.FromSeconds(1.9), TimeSpan.FromSeconds(2.5));
        Assert.Equal(ErrorCode.ProtocolMismatch, early.Failure!.Code);
        Assert.True(early.Retrying);
        Assert.Null((await link.DiagnoseAsync()).Failure);
        Assert.Equal(2, Volatile.Read(ref attempts));
    }

    [Fact]
    public async Task ACallThatFindsTheConnectionBusyStartsNoSeries()
    {
        await using var bridge = new TestBridge();
        var errors = new StringWriter();
        await using (var link = new BridgeLink(bridge.CreateClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(errors)))
        {
            var exchange = await link.AskAsync<StatusReport>(async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return default;
            });
            Assert.Equal(ConnectionFinding.SilentUntilDeadline, exchange.Failure!.Reason);
            Assert.Contains("nicht mehr von selbst", ConnectionView.From(exchange).Hint, StringComparison.Ordinal);
            link.Renew();
            await Task.Delay(300);
            Assert.Null((await link.AskAsync((connection, token) => connection.RequestStatusAsync(new StatusRequest(Guid.NewGuid()), token))).Failure);
        }
        Assert.Equal("wavelab-mcp: connected", errors.ToString().TrimEnd());
    }

    [Fact]
    public async Task TwoAdaptersSeeTheSameSessionGeneration()
    {
        await using var bridge = new TestBridge();
        await using var first = TestClient.Start(bridge.CreateClient());
        await using var second = TestClient.Start(bridge.CreateClient());
        await Task.WhenAll(first.NegotiateAsync("2025-11-25"), second.NegotiateAsync(TestClient.Modern));
        var replies = await Task.WhenAll(first.CallAsync("wavelab_status"), second.CallAsync("wavelab_status"));
        Assert.All(replies, reply => Assert.Equal(7, Data(reply).GetProperty("session_generation").GetProperty("value").GetInt64()));
    }

    [Fact]
    public async Task ALostConnectionIsReportedAndThenReplacedOnce()
    {
        await using var bridge = new TestBridge();
        await using var client = TestClient.Start(bridge.CreateClient());
        await client.NegotiateAsync("2025-11-25");
        Assert.True(Verified(await client.CallAsync("wavelab_status")));

        var answer = bridge.Answer;
        bridge.Answer = _ => null;
        var lost = Data(await client.CallAsync("wavelab_status")).GetProperty("connection");
        Assert.Equal("disconnected", lost.GetProperty("code").GetString());
        Assert.Contains("versucht es noch", lost.GetProperty("hint").GetString(), StringComparison.Ordinal);

        bridge.Answer = answer;
        var waited = Stopwatch.StartNew();
        while (!Verified(await client.CallAsync("wavelab_status")))
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20));
        await client.EndAsync();
        Assert.Equal(["wavelab-mcp: connected", "wavelab-mcp: disconnected (ClosedEarly)", "wavelab-mcp: connected"], Lines(client));
    }

    [Fact]
    public async Task TwoCallsThatNoticeTheSameLossStartOneSeries()
    {
        await using var bridge = new TestBridge();
        var errors = new StringWriter();
        await using (var link = new BridgeLink(bridge.CreateClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(errors)))
        {
            var failure = ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly);
            async Task<(StatusReport?, ConnectionFailure?)> Lose(ClientConnection connection, CancellationToken token)
            {
                await Task.Delay(200, token);
                return (null, failure);
            }
            // From here on a call takes the connection at once, so the second one waits with the one that the first one loses.
            Assert.Null((await link.DiagnoseAsync()).Failure);
            var results = await Task.WhenAll(link.AskAsync(Lose), link.AskAsync(Lose));
            Assert.All(results, result => Assert.Equal(failure, result.Failure));
        }
        Assert.Single(errors.ToString().Split(Environment.NewLine), line => line.Contains("disconnected", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASilentBridgeCostsAtMostTheDeadlineOfTheAnswer()
    {
        await using var bridge = new TestBridge { Answer = _ => [] };
        await using var client = TestClient.Start(bridge.CreateClient());
        await client.NegotiateAsync("2025-11-25");
        await AssertAnswersInTimeAsync(client);
    }

    [Fact]
    public async Task AnAttemptThatNeverReturnsDoesNotHoldUpTheAnswer()
    {
        var release = new TaskCompletionSource<(ClientConnection?, ConnectionFailure?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var client = TestClient.Start(_ => release.Task);
        await client.NegotiateAsync("2025-11-25");
        await AssertAnswersInTimeAsync(client);
        release.SetResult((null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ForeignListener)));
    }

    [Fact]
    public async Task AnUnexpectedErrorIsReportedWithoutItsMessage()
    {
        await using var client = TestClient.Start(_ => throw new InvalidOperationException("C:/Users/Testname/geheim-4711"));
        await AssertFailureAsync(client, "disconnected", "closed_early");
        await client.EndAsync();
        Assert.Contains("wavelab-mcp: unexpected InvalidOperationException", Lines(client));
        Assert.DoesNotContain("geheim", client.Errors.ToString() + string.Concat(client.Output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EndingDuringAnAttemptReportsNoFinding()
    {
        var errors = new StringWriter();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<(ClientConnection?, ConnectionFailure?)> Wait(CancellationToken token)
        {
            entered.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return default;
        }
        await using (var link = new BridgeLink(Wait, TimeProvider.System, new ErrorLog(errors)))
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("", errors.ToString());
    }

    [Fact]
    public void TheErrorChannelIsBounded()
    {
        var errors = new StringWriter();
        var log = new ErrorLog(errors);
        for (int i = 0; i < 2 * ErrorLog.MaxLines; i++)
            log.Write("x");
        Assert.Equal(ErrorLog.MaxLines, errors.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task APlatformWithoutProofOfIdentityNeverConnects()
    {
        var local = new NoLocalIdentity();
        Assert.Null(await local.ReadAsync(true, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => local.OpenIssuerAsync([], null!, CancellationToken.None).AsTask());
    }

    private static async Task AssertFailureAsync(TestClient client, string code, string reason, bool retrying = true)
    {
        await client.NegotiateAsync("2025-11-25");
        foreach (string tool in Tools)
        {
            var reply = await client.CallAsync(tool);
            Assert.True(reply.GetProperty("result").GetProperty("isError").GetBoolean());
            var connection = Data(reply).GetProperty("connection");
            Assert.False(connection.GetProperty("verified").GetBoolean());
            Assert.Equal(code, connection.GetProperty("code").GetString());
            Assert.Equal(reason, connection.GetProperty("reason").GetString());
            Assert.Contains(retrying ? "versucht es noch" : "nicht mehr von selbst", connection.GetProperty("hint").GetString(), StringComparison.Ordinal);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20));
            await Task.Delay(10);
        }
    }

    private static async Task AssertFindsALateBridgeAsync(string trigger)
    {
        await using var bridge = new TestBridge();
        bool started = false;
        int attempts = 0;
        Task<(ClientConnection?, ConnectionFailure?)> Connect(CancellationToken token)
        {
            Interlocked.Increment(ref attempts);
            return Volatile.Read(ref started)
                ? bridge.CreateClient().ConnectOnceAsync(token)
                : Task.FromResult<(ClientConnection?, ConnectionFailure?)>((null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.NoListener)));
        }
        await using var client = TestClient.Start(Connect);
        await client.NegotiateAsync("2025-11-25");
        await WaitUntilAsync(() => Volatile.Read(ref attempts) == ReconnectPolicy.MaxAttempts);
        Volatile.Write(ref started, true);
        await Task.Delay(1000);
        Assert.Equal(ReconnectPolicy.MaxAttempts, Volatile.Read(ref attempts));

        if (trigger == "tools/list")
        {
            var list = (await client.RequestAsync(trigger)).GetProperty("result").GetProperty("tools");
            Assert.Equal(Tools, list.EnumerateArray().Select(tool => tool.GetProperty("name").GetString()));
        }
        else
        {
            // The call that starts the series already delivers what the bridge says.
            Assert.True(Verified(await client.CallAsync(trigger)));
            Assert.True(bridge.Received.TryDequeue(out _));
        }
        await WaitUntilAsync(() => client.Errors.ToString().Contains("connected" + Environment.NewLine, StringComparison.Ordinal));
        Assert.Empty(bridge.Received);

        var fresh = await client.CallAsync("wavelab_status");
        Assert.True(Verified(fresh));
        Assert.Equal(7, Data(fresh).GetProperty("session_generation").GetProperty("value").GetInt64());
        Assert.Single(bridge.Received);
        Assert.Equal(ReconnectPolicy.MaxAttempts + 1, Volatile.Read(ref attempts));
    }

    private static async Task AssertAnswersInTimeAsync(TestClient client)
    {
        var taken = Stopwatch.StartNew();
        var connection = Data(await client.CallAsync("diagnostics")).GetProperty("connection");
        Assert.InRange(taken.Elapsed, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
        Assert.Equal("disconnected", connection.GetProperty("code").GetString());
        Assert.Equal("silent_until_deadline", connection.GetProperty("reason").GetString());
    }

    private static JsonElement Data(JsonElement reply) => reply.GetProperty("result").GetProperty("structuredContent");

    private static bool Verified(JsonElement reply) => Data(reply).GetProperty("connection").GetProperty("verified").GetBoolean();

    private static string[] Lines(TestClient client) =>
        client.Errors.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
