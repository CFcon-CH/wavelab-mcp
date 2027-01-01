using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Adapter.Tools;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Client;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Adapter.Tests.Host;

/// <summary>The changing list with one further tool, which exists only here.</summary>
public sealed class ToolListChangesTests(ITestOutputHelper report)
{
    private const string Further = "test_tool";
    private const string Changed = "notifications/tools/list_changed";
    private static readonly string[] Base = ["wavelab_status", "diagnostics"];
    private static readonly string[] Full = [.. Base, Further];

    public static TheoryData<string> Versions => [.. TestClient.Versions];

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task TheFurtherToolComesAndGoesWithTheConnectionAndEachChangeIsReportedOnce(string version)
    {
        await using var bridge = new TestBridge { Answer = Answer(true) };
        bool started = false;
        Task<(ClientConnection?, ConnectionFailure?)> Connect(CancellationToken token) => Volatile.Read(ref started)
            ? bridge.CreateClient().ConnectOnceAsync(token)
            : Task.FromResult<(ClientConnection?, ConnectionFailure?)>((null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.NoListener)));
        await using var client = TestClient.Start(Connect, Tools());
        int? subscription = await PrepareAsync(client, version);
        Assert.Equal(Base, await ListAsync(client));

        Volatile.Write(ref started, true);
        AssertChange(await client.NextNotificationAsync(), subscription);
        Assert.Equal(Full, await ListAsync(client));

        // The bridge ends unnoticed. The next list finds that out and shows nothing old.
        bridge.Answer = _ => null;
        Assert.Equal(Base, await ListAsync(client));
        AssertChange(await client.NextNotificationAsync(), subscription);

        // Each call may start a series, and none of them waits for it.
        bridge.Answer = Answer(true);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while ((await ListAsync(client)).Length == Base.Length)
            await Task.Delay(50, limit.Token);
        AssertChange(await client.NextNotificationAsync(), subscription);
        Assert.Equal(Full, await ListAsync(client));

        // An open subscription ends with standard input and is not answered any more.
        await client.EndAsync();
        client.Record(report);
        Assert.Equal(3, client.Notifications.Count(IsChange));
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task AChangeBeforeTheFirstListIsReportedOnce(string version)
    {
        await using var bridge = new TestBridge { Answer = Answer(false) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools());
        int? subscription = await PrepareAsync(client, version);
        await client.CallAsync("diagnostics");
        Assert.DoesNotContain(client.Notifications, IsChange);

        bridge.Answer = Answer(true);
        await client.CallAsync("diagnostics");
        AssertChange(await client.NextNotificationAsync(), subscription);
        Assert.Equal(Full, await ListAsync(client));
        await client.EndAsync();
        Assert.Single(client.Notifications, IsChange);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task AChangeBeforeTheClientMayReceiveItFollowsOnce(string version)
    {
        await using var bridge = new TestBridge { Answer = Answer(true) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools());
        // The adapter takes in the release before the client says anything.
        await WaitForRequestAsync(bridge);
        await Task.Delay(300);
        int? subscription = await PrepareAsync(client, version);
        AssertChange(await client.NextNotificationAsync(), subscription);
        Assert.Equal(Full, await ListAsync(client));
        await client.EndAsync();
        Assert.Single(client.Notifications, IsChange);
        // The reply to the first request comes first.
        Assert.Contains("\"result\"", client.Output[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASubscriptionWithoutTheToolListDoesNotUseUpTheReport()
    {
        await using var bridge = new TestBridge { Answer = Answer(true) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools());
        await client.NegotiateAsync(TestClient.Modern);
        await client.RequestWithoutReplyAsync("subscriptions/listen",
            new JsonObject { ["notifications"] = new JsonObject { ["promptsListChanged"] = true } });
        var granted = (await client.NextNotificationAsync()).GetProperty("params").GetProperty("notifications");
        Assert.Empty(granted.EnumerateObject());
        // The adapter takes in the release while nobody listens for it.
        await client.CallAsync("diagnostics");

        int? subscription = await PrepareAsync(client, TestClient.Modern);
        AssertChange(await client.NextNotificationAsync(), subscription);
        Assert.Equal(Full, await ListAsync(client));
        await client.EndAsync();
        Assert.Single(client.Notifications, IsChange);
    }

    /// <summary>Only the adapter acknowledges a subscription. From a client the message means nothing, whatever it contains.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(""","params":null""")]
    [InlineData(""","params":{}""")]
    [InlineData(""","params":{"notifications":{"toolsListChanged":true}}""")]
    public async Task AnAcknowledgementFromTheClientDoesNotUseUpTheReport(string parameters)
    {
        await using var bridge = new TestBridge { Answer = Answer(true) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools());
        await client.NegotiateAsync(TestClient.Modern);
        await client.SendAsync($$"""{"jsonrpc":"2.0","method":"{{NotificationMethods.SubscriptionsAcknowledgedNotification}}"{{parameters}}}""");
        // The adapter takes in the release while nobody listens for it.
        await client.CallAsync("diagnostics");

        int? subscription = await PrepareAsync(client, TestClient.Modern);
        AssertChange(await client.NextNotificationAsync(), subscription);
        await client.EndAsync();
        Assert.Single(client.Notifications, IsChange);
    }

    [Fact]
    public async Task WithoutASubscriptionTheNewestVersionGetsNoMessageButTheRightList()
    {
        await using var bridge = new TestBridge { Answer = Answer(false) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools());
        await client.NegotiateAsync(TestClient.Modern);
        Assert.Equal(Base, await ConnectedListAsync(client));
        bridge.Answer = Answer(true);
        Assert.Equal(Full, await ListAsync(client));
        await client.EndAsync();
        Assert.Empty(client.Notifications);
    }

    [Theory]
    [InlineData(Peer.Foreign)]
    [InlineData(Peer.WrongTicket)]
    [InlineData(Peer.WrongVersion)]
    [InlineData(Peer.Silent)]
    [InlineData(Peer.ClosesEarly)]
    [InlineData(Peer.AnswersInvalid)]
    public async Task AFailedCheckDoesNotChangeTheList(Peer peer)
    {
        await using var bridge = new TestBridge(peer) { Answer = Answer(true) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools());
        await client.NegotiateAsync("2025-11-25");
        Assert.Equal(Base, await ListAsync(client));
        Assert.True((await client.CallAsync("diagnostics")).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(Base, await ListAsync(client));
        await client.EndAsync();
        Assert.Empty(client.Notifications);
    }

    [Fact]
    public async Task AMissingBlockIsNoReleaseAndEveryReportCounts()
    {
        await using var bridge = new TestBridge { Answer = Answer(false) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools());
        await client.NegotiateAsync("2025-11-25");
        Assert.Equal(Base, await ConnectedListAsync(client));

        bridge.Answer = Answer(true);
        await client.CallAsync("diagnostics");
        AssertChange(await client.NextNotificationAsync(), null);
        Assert.Equal(Full, await ListAsync(client));

        // Withdrawn while the connection stays.
        bridge.Answer = Answer(false);
        Assert.Equal(Base, await ListAsync(client));
        AssertChange(await client.NextNotificationAsync(), null);
        await client.EndAsync();
        Assert.Equal(2, client.Notifications.Count);
        Assert.Equal("wavelab-mcp: connected", client.Errors.ToString().TrimEnd());
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task AKnownToolWithoutABridgeIsAToolResultAndAnUnknownOneAProtocolError(string version)
    {
        int calls = 0;
        await using var client = TestClient.Start(TestBridge.CreateLonelyClient().ConnectOnceAsync, Tools(() => calls++));
        await client.NegotiateAsync(version);
        var result = (await client.CallAsync(Further)).GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.StartsWith("bridge_not_running: ", result.GetProperty("content")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(-32602, (await client.CallAsync("other_tool")).GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task AKnownToolWithABridgeIsCalled()
    {
        int calls = 0;
        await using var bridge = new TestBridge { Answer = Answer(true) };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, Tools(() => calls++));
        await client.NegotiateAsync("2025-11-25");
        Assert.Equal("done", (await client.CallAsync(Further)).GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ABridgeThatAdmitsAndThenFailsCausesNoFurtherAttempts()
    {
        await using var bridge = new TestBridge { Answer = _ => null };
        int attempts = 0;
        Task<(ClientConnection?, ConnectionFailure?)> Connect(CancellationToken token)
        {
            Interlocked.Increment(ref attempts);
            return bridge.CreateClient().ConnectOnceAsync(token);
        }
        await using var link = Listen(new BridgeLink(Connect, TimeProvider.System, new ErrorLog(TextWriter.Null)));
        await Task.Delay(1500);
        Assert.Equal(1, Volatile.Read(ref attempts));
        Assert.Single(bridge.Received);
    }

    [Fact]
    public async Task TheEndOfTheAdapterIsNoLoss()
    {
        await using var bridge = new TestBridge { Answer = _ => [] };
        var errors = new StringWriter();
        await using (Listen(new BridgeLink(bridge.CreateClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(errors))))
            await WaitForRequestAsync(bridge);
        Assert.Equal("wavelab-mcp: connected", errors.ToString().TrimEnd());
    }

    [Fact]
    public async Task ABusyConnectionKeepsItsReleases()
    {
        await using var bridge = new TestBridge { Answer = Answer(true) };
        await using var link = Listen(new BridgeLink(bridge.CreateClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(TextWriter.Null)));
        Assert.Null((await link.DiagnoseAsync()).Failure);
        var busy = new TaskCompletionSource<(StatusReport?, ConnectionFailure?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asking = link.AskAsync((_, _) => busy.Task);
        await link.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([CapabilityName.ListClips], link.Released);
        busy.SetResult((null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly)));
        await asking;
        Assert.Empty(link.Released);
    }

    [Fact]
    public async Task AnExchangeThatOutlivesTheAdapterStillEnds()
    {
        await using var bridge = new TestBridge { Answer = Answer(true) };
        var link = new BridgeLink(bridge.CreateClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(TextWriter.Null));
        Assert.Null((await link.DiagnoseAsync()).Failure);
        var busy = new TaskCompletionSource<(StatusReport?, ConnectionFailure?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asking = link.AskAsync((_, _) => busy.Task);
        await link.DisposeAsync();
        busy.SetResult((null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly)));
        Assert.NotNull((await asking).Failure);
    }

    private static BridgeLink Listen(BridgeLink link)
    {
        link.ReleasesChanged += () => { };
        return link;
    }

    private static async Task WaitForRequestAsync(TestBridge bridge)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (bridge.Received.IsEmpty)
            await Task.Delay(20, limit.Token);
    }

    private static Func<BridgeMessage, byte[]?> Answer(bool released) =>
        TestBridge.AnswerWith(TestBridge.Status, null, new CapabilityFinding(CapabilityName.ListClips, null, released));

    private static ToolList Tools(Action? called = null) => new(new ToolEntry(
        new Tool { Name = Further, InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }) },
        CapabilityName.ListClips,
        (_, _, _) =>
        {
            called?.Invoke();
            return Task.FromResult(new CallToolResult { Content = [new TextContentBlock { Text = "done" }] });
        }));

    /// <summary>Selects the version, checks that it announces the message, and subscribes where the version asks for it.</summary>
    private static async Task<int?> PrepareAsync(TestClient client, string version)
    {
        await client.NegotiateAsync(version);
        if (version != TestClient.Modern)
        {
            Assert.True(client.AnnouncesChanges);
            return null;
        }
        var capabilities = (await client.RequestAsync("server/discover")).GetProperty("result").GetProperty("capabilities");
        Assert.True(capabilities.GetProperty("tools").GetProperty("listChanged").GetBoolean());
        int id = await client.RequestWithoutReplyAsync("subscriptions/listen",
            new JsonObject { ["notifications"] = new JsonObject { ["toolsListChanged"] = true } });
        var granted = (await client.NextNotificationAsync()).GetProperty("params").GetProperty("notifications");
        Assert.True(granted.GetProperty("toolsListChanged").GetBoolean());
        return id;
    }

    private static bool IsChange(JsonElement message) => message.GetProperty("method").GetString() == Changed;

    private static void AssertChange(JsonElement message, int? subscription)
    {
        Assert.True(IsChange(message));
        if (subscription is { } id)
            Assert.Equal(id, message.GetProperty("params").GetProperty("_meta").GetProperty("io.modelcontextprotocol/subscriptionId").GetInt32());
    }

    /// <summary>The first status waits for the connection.</summary>
    private static async Task<string[]> ConnectedListAsync(TestClient client)
    {
        Assert.False((await client.CallAsync("wavelab_status")).GetProperty("result").GetProperty("isError").GetBoolean());
        return await ListAsync(client);
    }

    private static async Task<string[]> ListAsync(TestClient client) =>
        [.. (await client.RequestAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!)];
}
