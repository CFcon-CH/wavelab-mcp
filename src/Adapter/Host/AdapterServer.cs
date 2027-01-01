using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WaveLab.Mcp.Adapter.Tools;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Adapter.Host;

/// <summary>Serves MCP on one transport until the client ends it.</summary>
internal static class AdapterServer
{
    public const string Name = "wavelab-mcp";
    private const string NewestHandshake = "2025-11-25";

    public static async Task RunAsync(ITransport transport, BridgeLink link)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = Name, Version = BridgeBuildInfo.Current.Version },
        };
        options.Handlers.ListToolsHandler = (_, _) =>
        {
            link.Renew();
            return ValueTask.FromResult(new ListToolsResult { Tools = ToolList.Tools });
        };
        options.Handlers.CallToolHandler = (request, _) => CallAsync(request, link);
        options.Filters.Message.IncomingFilters.Add(next => (context, token) =>
        {
            OfferCheckedVersion(context.JsonRpcMessage);
            RefuseMalformedCall(context.JsonRpcMessage);
            return next(context, token);
        });
        // No logger: the SDK would write client data to the error channel.
        await using var server = McpServer.Create(transport, options);
        await server.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The SDK would accept two older versions that <see cref="McpErrorLayer"/> does not cover and that have no typed results.
    /// As the specification provides, such a client is offered another version instead.
    /// </summary>
    private static void OfferCheckedVersion(JsonRpcMessage message)
    {
        if (message is JsonRpcRequest { Method: RequestMethods.Initialize, Params: JsonObject handshake }
            && handshake["protocolVersion"]?.ToString() is "2024-11-05" or "2025-03-26")
            handshake["protocolVersion"] = NewestHandshake;
    }

    /// <summary>
    /// The SDK would report a wrong type as an internal error and take <c>"arguments": null</c> for a call without arguments.
    /// Both are malformed requests, which are protocol errors in every version of <see cref="McpErrorLayer"/>.
    /// </summary>
    private static void RefuseMalformedCall(JsonRpcMessage message)
    {
        if (message is JsonRpcRequest { Method: RequestMethods.ToolsCall, Params: { } call } && !IsWellFormed(call))
            throw new McpProtocolException("Ungültiger Werkzeugaufruf.", McpErrorCode.InvalidParams);
    }

    private static bool IsWellFormed(JsonNode call)
    {
        try
        {
            call.Deserialize<CallToolRequestParams>(McpJsonUtilities.DefaultOptions);
        }
        catch (JsonException)
        {
            return false;
        }
        return !call.AsObject().TryGetPropertyValue("arguments", out JsonNode? arguments) || arguments is not null;
    }

    private static async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> request, BridgeLink link)
    {
        // Neither text repeats what the client has sent. A call without parameters arrives as null.
        CallToolRequestParams? call = request.Params;
        if (ToolList.Find(call?.Name) is not { } tool)
            throw new McpProtocolException("Unbekanntes Werkzeug.", McpErrorCode.InvalidParams);
        if (call!.Arguments is not { Count: > 0 })
            return await tool(link).ConfigureAwait(false);

        ErrorEntry refusal = ErrorCatalog.Get(ErrorCode.InvalidArguments);
        string text = $"{refusal.WireName}: {refusal.Answer}";
        string version = request.Server.NegotiatedProtocolVersion ?? NewestHandshake;
        if (McpErrorLayer.For(version, McpFault.InvalidArguments) == McpLayer.JsonRpcError)
            throw new McpProtocolException(text, McpErrorCode.InvalidParams);
        return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = text }] };
    }
}
