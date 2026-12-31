using System.Diagnostics;
using System.Text.Json;
using WaveLab.Mcp.Adapter.Host;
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
        await AssertFailureAsync(client, "bridge_not_running", "no_listener", retrying: true);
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
            var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int waiting = 0;
            async Task<(StatusReport?, ConnectionFailure?)> Lose(ClientConnection connection, CancellationToken token)
            {
                if (Interlocked.Increment(ref waiting) == 2)
                    both.SetResult();
                await both.Task.WaitAsync(token);
                return (null, failure);
            }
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
        await AssertFailureAsync(client, "disconnected", "closed_early", retrying: true);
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

    private static async Task AssertFailureAsync(TestClient client, string code, string reason, bool retrying)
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
            // The first answer may arrive just before the series has ended.
            if (retrying)
                Assert.Contains("versucht es noch", connection.GetProperty("hint").GetString(), StringComparison.Ordinal);
        }
        if (retrying)
            return;
        await Task.Delay(100);
        var last = Data(await client.CallAsync(Tools[0])).GetProperty("connection");
        Assert.Contains("nicht mehr von selbst", last.GetProperty("hint").GetString(), StringComparison.Ordinal);
        Assert.InRange(last.GetProperty("age_ms").GetInt64(), 50, 60_000);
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
