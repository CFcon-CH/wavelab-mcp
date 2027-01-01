using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Adapter.Tests.Host;

public sealed class AdapterServerTests
{
    private const string Secret = "geheim-4711";
    private const string UnknownTool = "Unbekanntes Werkzeug.";
    private const string MalformedCall = "Ungültiger Werkzeugaufruf.";

    public static TheoryData<string> Versions => [.. TestClient.Versions];

    [Theory]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2025-11-25", "2025-11-25")]
    [InlineData("2024-11-05", "2025-11-25")]
    [InlineData("2025-03-26", "2025-11-25")]
    [InlineData("1999-01-01", "2025-11-25")]
    public async Task OnlyVersionsWithACheckedErrorLayerAreNegotiated(string requested, string expected)
    {
        await using var client = TestClient.Start(TestBridge.CreateLonelyClient());
        Assert.Equal(expected, await client.NegotiateAsync(requested));
        AssertRefusal(await client.CallAsync("diagnostics", new JsonObject { ["x"] = 1 }), expected);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task UnknownFieldsAreRefusedOnTheLayerOfTheVersion(string version)
    {
        await using var bridge = new TestBridge();
        await using var client = TestClient.Start(bridge.CreateClient());
        await client.NegotiateAsync(version);
        foreach (string tool in new[] { "wavelab_status", "diagnostics" })
            AssertRefusal(await client.CallAsync(tool, new JsonObject { [Secret] = Secret }), version);
        await client.EndAsync();
        Assert.DoesNotContain(client.Output, line => line.Contains(Secret, StringComparison.Ordinal));
        Assert.DoesNotContain(Secret, client.Errors.ToString(), StringComparison.Ordinal);
        Assert.Empty(bridge.Received);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task UnknownToolsAndMalformedCallsAreProtocolErrors(string version)
    {
        await using var bridge = new TestBridge();
        await using var client = TestClient.Start(bridge.CreateClient());
        await client.NegotiateAsync(version);
        AssertInvalidParams(await client.CallAsync(Secret), UnknownTool);
        AssertInvalidParams(await client.CallAsync("Diagnostics"), UnknownTool);
        foreach (JsonNode? arguments in new JsonNode?[] { null, new JsonArray(), new JsonArray(Secret), Secret, 5, true })
            AssertInvalidParams(await client.RequestAsync("tools/call", new JsonObject { ["name"] = "diagnostics", ["arguments"] = arguments }), MalformedCall);
        AssertInvalidParams(await client.RequestAsync("tools/call", new JsonObject { ["name"] = 5 }), MalformedCall);
        AssertInvalidParams(await client.RequestAsync("tools/call", new JsonObject { ["arguments"] = new JsonObject() }), MalformedCall);
        Assert.DoesNotContain(client.Output, line => line.Contains(Secret, StringComparison.Ordinal));
        Assert.Empty(bridge.Received);

        var reply = await client.CallAsync("diagnostics", new JsonObject());
        Assert.False(reply.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Single(bridge.Received);
    }

    [Fact]
    public async Task ParametersOfAWrongTypeAreProtocolErrors()
    {
        await using var client = TestClient.Start(TestBridge.CreateLonelyClient());
        await client.NegotiateAsync("2025-11-25");
        AssertInvalidParams(await client.RequestAsync("tools/call"), UnknownTool);
        foreach (string parameters in new[] { "[]", """{"name":"diagnostics","_meta":5}""" })
        {
            await client.SendAsync($$"""{"jsonrpc":"2.0","id":900,"method":"tools/call","params":{{parameters}}}""");
            AssertInvalidParams(await client.ReadAsync(), MalformedCall);
        }
    }

    [Fact]
    public async Task ACallBeforeTheHandshakeIsTreatedLikeTheNewestHandshakeVersion()
    {
        await using var client = TestClient.Start(TestBridge.CreateLonelyClient());
        AssertRefusal(await client.CallAsync("diagnostics", new JsonObject { ["x"] = 1 }), "2025-11-25");
    }

    [Fact]
    public async Task AHandshakeWithoutAVersionIsAnswered()
    {
        await using var client = TestClient.Start(TestBridge.CreateLonelyClient());
        Assert.True((await client.RequestAsync("initialize", [])).TryGetProperty("error", out _));
        var reply = await client.RequestAsync("initialize");
        Assert.Equal("2025-11-25", reply.GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    [Fact]
    public async Task BrokenInputLeavesOnlyValidMessagesOnStandardOutput()
    {
        await using var client = TestClient.Start(TestBridge.CreateLonelyClient());
        await client.NegotiateAsync("2025-11-25");
        await client.SendAsync(Secret);
        await client.SendAsync("[]");
        await client.SendAsync("");
        await client.SendAsync($$"""{"jsonrpc":"2.0","id":900,"method":"{{Secret}}""");
        Assert.Equal(-32700, (await client.ReadAsync()).GetProperty("error").GetProperty("code").GetInt32());
        await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"notifications/{{{Secret}}}","params":{"a":"{{{Secret}}}"}}""");
        // The next line on standard output already belongs to this request.
        var reply = await client.CallAsync("wavelab_status");
        Assert.True(reply.GetProperty("result").GetProperty("isError").GetBoolean());
        await client.EndAsync();
        Assert.DoesNotContain(client.Output, line => line.Contains(Secret, StringComparison.Ordinal));
        Assert.DoesNotContain(Secret, client.Errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARealClientReachesBothToolsWithoutPlacingAnOrder()
    {
        await using var bridge = new TestBridge();
        var toAdapter = new Pipe();
        var fromAdapter = new Pipe();
        await using var link = new BridgeLink(bridge.CreateClient().ConnectOnceAsync, TimeProvider.System, new ErrorLog(TextWriter.Null));
        await using var transport = new StreamServerTransport(toAdapter.Reader.AsStream(), fromAdapter.Writer.AsStream());
        Task running = AdapterServer.RunAsync(transport, link);
        await using (var client = await McpClient.CreateAsync(new StreamClientTransport(toAdapter.Writer.AsStream(), fromAdapter.Reader.AsStream())))
        {
            Assert.Equal("wavelab-mcp", client.ServerInfo?.Name);
            var tools = await client.ListToolsAsync();
            Assert.Equal(["wavelab_status", "diagnostics"], tools.Select(tool => tool.Name));
            foreach (var tool in tools)
                Assert.False((await client.CallToolAsync(tool.Name)).IsError);
        }
        await toAdapter.Writer.CompleteAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        // The product also asks for the releases on its own.
        Assert.Single(bridge.Received, message => message is StatusRequest);
        Assert.All(bridge.Received, message => Assert.True(message is StatusRequest or DiagnosticsRequest));
    }

    private static void AssertInvalidParams(JsonElement reply, string message)
    {
        var error = reply.GetProperty("error");
        Assert.Equal(-32602, error.GetProperty("code").GetInt32());
        Assert.Equal(message, error.GetProperty("message").GetString());
    }

    private static void AssertRefusal(JsonElement reply, string version)
    {
        if (version == "2025-06-18")
        {
            var error = reply.GetProperty("error");
            Assert.Equal(-32602, error.GetProperty("code").GetInt32());
            Assert.StartsWith("invalid_arguments: ", error.GetProperty("message").GetString(), StringComparison.Ordinal);
            return;
        }
        var result = reply.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.StartsWith("invalid_arguments: ", result.GetProperty("content")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
    }
}
