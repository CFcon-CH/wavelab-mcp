using System.Text.Json;
using System.Text.Json.Nodes;
using WaveLab.Mcp.Adapter.Tests.Host;
using WaveLab.Mcp.Adapter.Tools;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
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
    [InlineData(null)]
    [InlineData("13.0.40")]
    public async Task ReadinessUsesTheObservationAndDoesNotSendAnOrder(string? version)
    {
        await using var bridge = new TestBridge();
        bridge.Answer = message => TestBridge.Encode(new DiagnosticsReport(((DiagnosticsRequest)message).CorrelationId, null,
            [new(CapabilityName.CheckReady, null, true)])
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
        Assert.Equal("check_ready", finding.GetProperty("capabilities")[0].GetString());
        Assert.All(bridge.Received, message => Assert.IsType<DiagnosticsRequest>(message));
    }
}