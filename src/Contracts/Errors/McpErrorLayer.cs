namespace WaveLab.Mcp.Contracts.Errors;

public enum McpFault
{
    /// <summary>The request itself is not a valid tool call.</summary>
    MalformedRequest,
    UnknownTool,

    /// <summary>A valid request whose arguments do not match the input schema.</summary>
    InvalidArguments,

    /// <summary>Arguments match the schema, but the tool refuses a value.</summary>
    InvalidInputData,

    /// <summary>Any other code of the catalog.</summary>
    DomainError,
}

public enum McpLayer
{
    JsonRpcError,

    /// <summary>Tool result with <c>isError</c> and a code. Rejected arguments use <see cref="ErrorCode.InvalidArguments"/>.</summary>
    ToolResult,
}

/// <summary>
/// Follows the section "Error Handling" of each listed MCP version. This is the target for the adapter,
/// not a statement about what an SDK supports.
/// </summary>
public static class McpErrorLayer
{
    private static readonly Dictionary<string, McpLayer> InvalidArgumentsByVersion = new(StringComparer.Ordinal)
    {
        ["2025-06-18"] = McpLayer.JsonRpcError,
        ["2025-11-25"] = McpLayer.ToolResult,
        ["2026-07-28"] = McpLayer.ToolResult,
    };

    /// <exception cref="ArgumentException">The version has not been checked against its specification.</exception>
    public static McpLayer For(string version, McpFault fault)
    {
        if (!InvalidArgumentsByVersion.TryGetValue(version, out McpLayer invalidArguments))
            throw new ArgumentException($"MCP version not checked: {version}", nameof(version));
        return fault switch
        {
            McpFault.MalformedRequest or McpFault.UnknownTool => McpLayer.JsonRpcError,
            McpFault.InvalidArguments => invalidArguments,
            _ => McpLayer.ToolResult,
        };
    }
}
