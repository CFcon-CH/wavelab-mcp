using System.Text.Json;
using WaveLab.Mcp.Adapter.Tests.Host;
using WaveLab.Mcp.Adapter.Tools;

namespace WaveLab.Mcp.Adapter.Tests.Tools;

public sealed class ToolListTests
{
    [Fact]
    public void StartPermissionMustBeABooleanRatherThanATextOrAnImplicitDefault()
    {
        var connect = ToolList.Product.Find("connect")!;
        Assert.False(connect.TryRead(null, out _));
        Assert.False(connect.TryRead(new Dictionary<string, JsonElement> { ["allow_start"] = JsonSerializer.SerializeToElement("true") }, out _));
        Assert.False(connect.TryRead(new Dictionary<string, JsonElement> { ["other"] = JsonSerializer.SerializeToElement(true) }, out _));
        Assert.True(connect.TryRead(new Dictionary<string, JsonElement> { ["allow_start"] = JsonSerializer.SerializeToElement(false) }, out string? value));
        Assert.Equal("false", value);
    }

    [Theory]
    [InlineData("2025-06-18", true)]
    [InlineData("2025-06-18", false)]
    [InlineData("2025-11-25", true)]
    [InlineData("2025-11-25", false)]
    [InlineData(TestClient.Modern, true)]
    [InlineData(TestClient.Modern, false)]
    public async Task WithoutAReleaseTheProductShowsOnlyTheBaseAndPromisesChanges(string version, bool withBridge)
    {
        await using var bridge = new TestBridge();
        var (tools, promised) = await ReadAsync(ToolList.Product, version, withBridge ? bridge : null);

        Assert.True(promised);
        Assert.Equal(["wavelab_status", "diagnostics"], tools.Select(tool => tool.GetProperty("name").GetString()));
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

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    [InlineData(TestClient.Modern)]
    public async Task AListThatCannotChangePromisesNoMessageAboutIt(string version)
    {
        var (tools, promised) = await ReadAsync(new ToolList(), version, null);

        Assert.False(promised);
        Assert.Equal(2, tools.Length);
    }

    private static async Task<(JsonElement[] Tools, bool Promised)> ReadAsync(ToolList list, string version, TestBridge? bridge)
    {
        await using var client = TestClient.Start((bridge?.CreateClient() ?? TestBridge.CreateLonelyClient()).ConnectOnceAsync, list);
        await client.NegotiateAsync(version);
        // The first call waits for the finding, so the list is read with a known connection.
        var reply = await client.CallAsync("wavelab_status");
        Assert.Equal(bridge is null, reply.GetProperty("result").GetProperty("isError").GetBoolean());

        JsonElement[] tools = [.. (await client.RequestAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray()];
        bool promised = version == TestClient.Modern
            ? (await client.RequestAsync("server/discover")).GetProperty("result").GetProperty("capabilities").GetProperty("tools").TryGetProperty("listChanged", out _)
            : client.AnnouncesChanges;
        return (tools, promised);
    }
}
