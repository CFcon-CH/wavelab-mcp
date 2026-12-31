using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Transport.Listener;

namespace WaveLab.Mcp.Adapter.Tests.Host;

/// <summary>The adapter as its own process, at the real port. The tests of one class never run at the same time.</summary>
public sealed class ProgramTests
{
    private const string Secret = "geheim-4711";

    [Fact]
    public async Task ARealClientStartsTheAdapterAndGetsBothAnswersWithoutABridge()
    {
        var errors = new ConcurrentQueue<string>();
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "Adapter.dll")],
            StandardErrorLines = errors.Enqueue,
        });
        await using (var client = await McpClient.CreateAsync(transport))
        {
            var tools = await client.ListToolsAsync();
            Assert.Equal(["wavelab_status", "diagnostics"], tools.Select(tool => tool.Name));
            foreach (var tool in tools)
            {
                var result = await client.CallToolAsync(tool.Name);
                Assert.True(result.IsError);
                Assert.Equal("bridge_not_running", result.StructuredContent!.Value.GetProperty("connection").GetProperty("code").GetString());
            }
        }
        Assert.All(errors, line => Assert.StartsWith("wavelab-mcp: ", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task BothChannelsStayCleanUntilStandardInputEnds()
    {
        await using var client = TestClient.StartProcess();
        await client.NegotiateAsync("2025-11-25");
        await client.SendAsync(Secret);
        await client.CallAsync("diagnostics");
        await client.CallAsync("diagnostics", new JsonObject { [Secret] = Secret });
        await client.CallAsync(Secret);
        await client.EndAsync();
        string errors = client.Errors.ToString();
        Assert.All(errors.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries),
            line => Assert.Equal("wavelab-mcp: bridge_not_running (NoListener)", line));
        Assert.NotEmpty(errors);
        Assert.DoesNotContain(client.Output, line => line.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TwoAdapterProcessesShareTheRealBridge()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var received = new ConcurrentQueue<BridgeMessage>();
        ValueTask<BridgeMessage> Dispatch(Guid connection, BridgeMessage message, CancellationToken token)
        {
            received.Enqueue(message);
            return ValueTask.FromResult(BridgeMessageCodec.Decode(TestBridge.AnswerWith(TestBridge.Status)(message)!).Message!);
        }
        var serving = BridgeListener.ServeAsync(new Ownership(), Dispatch, new(_ => { }, _ => { }), TimeProvider.System, stop.Token);
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            // There is no proof of identity on this platform and therefore no bridge.
            Assert.Equal(ErrorCode.InstallationUnproven, await serving);
            return;
        }
        await using (var first = TestClient.StartProcess())
        await using (var second = TestClient.StartProcess())
        {
            foreach (var client in new[] { first, second })
            {
                await client.NegotiateAsync("2025-11-25");
                var status = await StatusOnceConnectedAsync(client);
                Assert.Equal(TestBridge.Status.Generation, status.GetProperty("session_generation").GetProperty("value").GetInt64());
                Assert.False((await client.CallAsync("diagnostics")).GetProperty("result").GetProperty("isError").GetBoolean());
            }
        }
        await stop.CancelAsync();
        Assert.Null(await serving.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.All(received, message => Assert.True(message is StatusRequest or DiagnosticsRequest));
    }

    /// <summary>The bridge opens its port shortly before its proof of identity, so the first attempt may fail.</summary>
    private static async Task<JsonElement> StatusOnceConnectedAsync(TestClient client)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var result = (await client.CallAsync("wavelab_status")).GetProperty("result");
            if (!result.GetProperty("isError").GetBoolean())
                return result.GetProperty("structuredContent");
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), result.ToString());
            await Task.Delay(200);
        }
    }

    private sealed class Ownership : ISessionOwnership
    {
        public bool IsHeld { get; private set; }

        public ErrorCode? Acquire()
        {
            IsHeld = true;
            return null;
        }

        public void Dispose() => IsHeld = false;
    }
}
