using System.Text.Json;
using System.Text.Json.Nodes;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Adapter.Tests.Host;
using WaveLab.Mcp.Adapter.Tools;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Adapter.Tests.Tools;

public sealed class ConnectToolsTests
{
    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    [InlineData(TestClient.Modern)]
    public async Task ListsReleasedToolsAndWithdrawsThemOnConnectionLoss(string version)
    {
        await using var bridge = new TestBridge();
        bridge.Answer = TestBridge.AnswerWith(TestBridge.Status, null,
            new(CapabilityName.Connect, null, true), new(CapabilityName.CheckReady, null, true));
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, ToolList.Product);
        await client.NegotiateAsync(version);
        await client.CallAsync("wavelab_status");
        var tools = (await client.RequestAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(["wavelab_status", "diagnostics", "connect", "check_ready"], tools.Select(tool => tool.GetProperty("name").GetString()));
        Assert.False(tools[2].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.Equal("boolean", tools[2].GetProperty("inputSchema").GetProperty("properties").GetProperty("allow_start").GetProperty("type").GetString());
        Assert.True(tools[3].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());

        bridge.Answer = _ => null;
        tools = (await client.RequestAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(["wavelab_status", "diagnostics"], tools.Select(tool => tool.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task CreatesAFreshOperationPerCallAndDoesNotResendALostAnswer()
    {
        await using var bridge = new TestBridge();
        var diagnose = TestBridge.AnswerWith(TestBridge.Status, null, new CapabilityFinding(CapabilityName.Connect, null, true));
        int calls = 0;
        bridge.Answer = message => message is OrderRequest order
            ? ++calls == 1 ? TestBridge.Encode(new OrderCompleted(order.CorrelationId, JsonSerializer.SerializeToElement(new { state = "connecting" }))) : null
            : diagnose(message);
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, ToolList.Product);
        await client.NegotiateAsync("2025-11-25");
        var first = (await client.CallAsync("connect", new JsonObject { ["allow_start"] = true })).GetProperty("result");
        Assert.Equal("connecting", first.GetProperty("structuredContent").GetProperty("state").GetString());
        var lost = (await client.CallAsync("connect", new JsonObject { ["allow_start"] = false })).GetProperty("result");
        Assert.True(lost.GetProperty("isError").GetBoolean());
        Assert.StartsWith("outcome_unknown:", lost.GetProperty("content")[0].GetProperty("text").GetString());
        OrderRequest[] orders = bridge.Received.OfType<OrderRequest>().ToArray();
        Assert.Equal(2, orders.Length);
        Assert.NotEqual(Guid.Empty, orders[0].OperationId);
        Assert.NotEqual(Guid.Empty, orders[1].OperationId);
        Assert.NotEqual(orders[0].OperationId, orders[1].OperationId);
        Assert.Equal([true, false], orders.Select(order => order.Arguments.GetProperty("allow_start").GetBoolean()));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"state\":false}")]
    public async Task ACompletionWithoutAStateDoesNotConfirmTheStart(string data)
    {
        await using var bridge = new TestBridge();
        var diagnose = TestBridge.AnswerWith(TestBridge.Status, null, new CapabilityFinding(CapabilityName.Connect, null, true));
        bridge.Answer = message => message is OrderRequest order
            ? TestBridge.Encode(new OrderCompleted(order.CorrelationId, JsonSerializer.Deserialize<JsonElement>(data)))
            : diagnose(message);
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, ToolList.Product);
        await client.NegotiateAsync("2025-11-25");
        var reply = (await client.CallAsync("connect", new JsonObject { ["allow_start"] = true })).GetProperty("result");
        Assert.True(reply.GetProperty("isError").GetBoolean());
        Assert.StartsWith("outcome_unknown:", reply.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Single(bridge.Received.OfType<OrderRequest>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("13.0.40")]
    public async Task ReadinessUsesTheObservationAndDoesNotSendAnOrder(string? version)
    {
        await using var bridge = new TestBridge();
        var sessionBlock = version is null ? new BlockFinding(ErrorCode.OutcomeUnknown) : null;
        bridge.Answer = message => TestBridge.Encode(new DiagnosticsReport(((DiagnosticsRequest)message).CorrelationId, sessionBlock,
            [new(CapabilityName.CheckReady, null, true), new(CapabilityName.Connect, new BlockFinding(null), false)])
        {
            Readiness = new ReadinessFinding(SessionState.Connecting, DateTimeOffset.UtcNow.AddSeconds(-2), version is null ? null : Version.Parse(version)),
        });
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, ToolList.Product);
        await client.NegotiateAsync("2025-11-25");
        var reply = (await client.CallAsync("check_ready")).GetProperty("result");
        var finding = reply.GetProperty("structuredContent");
        Assert.Equal("connecting", finding.GetProperty("state").GetString());
        Assert.True(finding.GetProperty("age_ms").GetInt64() >= 1900);
        Assert.Equal(version, finding.GetProperty("wavelab_version").GetString());
        Assert.Equal(version is not null, finding.GetProperty("version_verified").GetBoolean());
        Assert.Equal(version is null ? "outcome_unknown" : null, finding.GetProperty("block").GetString());
        Assert.Equal("check_ready", finding.GetProperty("capabilities")[0].GetString());
        Assert.All(bridge.Received, message => Assert.IsType<DiagnosticsRequest>(message));
    }

    [Theory]
    [InlineData("wave_lab_already_running", "WaveLab läuft bereits. Es wurde kein zweites gestartet. Bitte speichere deine Arbeit, schliesse WaveLab und verbinde dich dann erneut.")]
    [InlineData("process_list_incomplete", "Die Prozessliste konnte nicht vollständig gelesen werden. WaveLab wurde nicht gestartet. Bitte prüfe, ob WaveLab geschlossen ist, und verbinde dich dann erneut.")]
    public async Task ReadinessShowsTheStartRefusalWithoutABlock(string reason, string message)
    {
        await using var bridge = new TestBridge();
        bridge.Answer = request =>
        {
            var report = new DiagnosticsReport(((DiagnosticsRequest)request).CorrelationId, null,
                [new(CapabilityName.CheckReady, null, true), new(CapabilityName.Connect, null, true)])
            {
                Readiness = new ReadinessFinding(SessionState.Disconnected, DateTimeOffset.UtcNow, null),
            };
            var wire = JsonNode.Parse(TestBridge.Encode(report))!;
            wire["readiness"]!["refusal_reason"] = reason;
            return JsonSerializer.SerializeToUtf8Bytes(wire);
        };
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, ToolList.Product);
        await client.NegotiateAsync("2025-11-25");
        var result = (await client.CallAsync("check_ready")).GetProperty("result");
        var finding = result.GetProperty("structuredContent");
        Assert.Equal("disconnected", finding.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, finding.GetProperty("block").ValueKind);
        Assert.Equal(reason, finding.GetProperty("refusal_reason").GetString());
        Assert.Equal(message, finding.GetProperty("refusal_message").GetString());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task NoReadinessAnswerWithoutBothAnObservationAndARelease(bool hasObservation, bool released)
    {
        await using var bridge = new TestBridge();
        bridge.Answer = message => TestBridge.Encode(new DiagnosticsReport(((DiagnosticsRequest)message).CorrelationId, null,
            [new(CapabilityName.Connect, null, true), new(CapabilityName.CheckReady, null, released)])
        {
            Readiness = hasObservation ? new ReadinessFinding(SessionState.Disconnected, DateTimeOffset.UtcNow, null) : null,
        });
        await using var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, ToolList.Product);
        await client.NegotiateAsync("2025-11-25");
        var result = (await client.CallAsync("check_ready")).GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.StartsWith("not_ready:", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task ConnectionLossAndExpiryLeaveNoReadinessResult()
    {
        using var output = new StringWriter();
        await using var link = new BridgeLink(TestBridge.CreateLonelyClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(output));
        var connect = ToolList.Product.Find("connect")!;
        var read = ToolList.Product.Find("check_ready")!;
        var ended = new CancellationToken(true);
        Assert.Equal(true, (await connect.Call(link, "true", ended)).IsError);
        Assert.Equal(true, (await read.Call(link, null, ended)).IsError);
        Assert.Equal(true, (await connect.Call(link, "true", CancellationToken.None)).IsError);
        Assert.Equal(true, (await read.Call(link, null, CancellationToken.None)).IsError);
    }
}