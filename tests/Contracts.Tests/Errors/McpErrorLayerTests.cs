using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Tests.Errors;

public sealed class McpErrorLayerTests
{
    [Theory]
    [InlineData("2025-06-18", McpLayer.JsonRpcError)]
    [InlineData("2025-11-25", McpLayer.ToolResult)]
    [InlineData("2026-07-28", McpLayer.ToolResult)]
    public void OnlyInvalidArgumentsDependOnTheNegotiatedVersion(string version, McpLayer invalidArguments)
    {
        Assert.Equal(McpLayer.JsonRpcError, McpErrorLayer.For(version, McpFault.MalformedRequest));
        Assert.Equal(McpLayer.JsonRpcError, McpErrorLayer.For(version, McpFault.UnknownTool));
        Assert.Equal(invalidArguments, McpErrorLayer.For(version, McpFault.InvalidArguments));
        Assert.Equal(McpLayer.ToolResult, McpErrorLayer.For(version, McpFault.InvalidInputData));
        Assert.Equal(McpLayer.ToolResult, McpErrorLayer.For(version, McpFault.DomainError));
    }

    [Theory]
    [InlineData("2024-11-05")]
    [InlineData("2027-01-01")]
    [InlineData("")]
    public void AnUncheckedVersionIsRefused(string version) =>
        Assert.Throws<ArgumentException>(() => McpErrorLayer.For(version, McpFault.DomainError));
}
