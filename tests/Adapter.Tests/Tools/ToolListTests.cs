using WaveLab.Mcp.Adapter.Tests.Host;

namespace WaveLab.Mcp.Adapter.Tests.Tools;

public sealed class ToolListTests
{
    [Theory]
    [InlineData("2025-06-18", true)]
    [InlineData("2025-06-18", false)]
    [InlineData("2025-11-25", true)]
    [InlineData("2025-11-25", false)]
    [InlineData(TestClient.Modern, true)]
    [InlineData(TestClient.Modern, false)]
    public async Task TheListIsFixedWithAndWithoutABridge(string version, bool withBridge)
    {
        await using var bridge = new TestBridge();
        await using var client = TestClient.Start(withBridge ? bridge.CreateClient() : TestBridge.CreateLonelyClient());
        await client.NegotiateAsync(version);
        // The first call waits for the finding, so the list is read with a known connection.
        var reply = await client.CallAsync("wavelab_status");
        Assert.Equal(!withBridge, reply.GetProperty("result").GetProperty("isError").GetBoolean());

        var tools = (await client.RequestAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();

        Assert.Equal(["wavelab_status", "diagnostics"], tools.Select(tool => tool.GetProperty("name").GetString()));
        // A list that cannot change promises no message about it.
        var capabilities = version == TestClient.Modern
            ? (await client.RequestAsync("server/discover")).GetProperty("result").GetProperty("capabilities").GetProperty("tools")
            : default;
        Assert.False(client.AnnouncesChanges);
        Assert.False(version == TestClient.Modern && capabilities.TryGetProperty("listChanged", out _));
        Assert.All(tools, tool =>
        {
            var input = tool.GetProperty("inputSchema");
            Assert.Equal("object", input.GetProperty("type").GetString());
            Assert.Empty(input.GetProperty("properties").EnumerateObject());
            Assert.False(input.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal("object", tool.GetProperty("outputSchema").GetProperty("type").GetString());
            Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        });
    }
}
