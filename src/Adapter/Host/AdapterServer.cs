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

    public static Task RunAsync(ITransport transport, BridgeLink link) => RunAsync(transport, link, ToolList.Product);

    public static async Task RunAsync(ITransport transport, BridgeLink link, ToolList tools)
    {
        var changes = new ToolListChanges(tools, link);
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = Name, Version = BridgeBuildInfo.Current.Version },
        };
        if (tools.CanChange)
        {
            // Without this no change is announced. A list that cannot change must not promise one.
            options.ToolCollection = changes;
            link.ReleasesChanged += changes.Check;
            options.Filters.Message.IncomingFilters.Add(next => (context, token) => PassAsync(next, context, EndsHandshake, changes, token));
            options.Filters.Message.OutgoingFilters.Add(next => (context, token) => PassAsync(next, context, GrantsReports, changes, token));
        }
        using var gone = new CancellationTokenSource();
        options.Handlers.ListToolsHandler = (_, _) => ListAsync(link, changes);
        options.Handlers.CallToolHandler = (request, token) => CallAsync(request, link, tools, gone.Token, token);
        options.Filters.Message.IncomingFilters.Add(next => (context, token) =>
        {
            OfferCheckedVersion(context.JsonRpcMessage);
            RefuseMalformedCall(context.JsonRpcMessage);
            return next(context, token);
        });
        // No logger: the SDK would write client data to the error channel.
        await using var server = McpServer.Create(transport, options);
        Task watching = CancelAfterAsync(transport.MessageReader.Completion, gone);
        await server.RunAsync().ConfigureAwait(false);
        await watching.ConfigureAwait(false);
    }

    /// <summary>After the end of the input the SDK waits for every running call. A measurement would hold up the end for its whole deadline.</summary>
    private static async Task CancelAfterAsync(Task input, CancellationTokenSource gone)
    {
        await input.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await gone.CancelAsync().ConfigureAwait(false);
    }

    /// <summary>No report may precede the end of the handshake or, since 2026-07-28, the acknowledged subscription.</summary>
    private static async Task PassAsync(McpMessageHandler next, MessageContext context, Func<JsonRpcNotification, bool> allowsReports,
        ToolListChanges changes, CancellationToken cancellationToken)
    {
        await next(context, cancellationToken).ConfigureAwait(false);
        if (context.JsonRpcMessage is JsonRpcNotification message && allowsReports(message))
            changes.Open();
    }

    private static bool EndsHandshake(JsonRpcNotification received) => received.Method == NotificationMethods.InitializedNotification;

    /// <summary>
    /// Only for what the SDK sends, so the fields exist. A client may send the same message with any content, which means nothing.
    /// A subscription may be acknowledged without the tool list. Reports would then still get lost.
    /// </summary>
    private static bool GrantsReports(JsonRpcNotification sent) =>
        sent.Method == NotificationMethods.SubscriptionsAcknowledgedNotification && (bool?)sent.Params!["notifications"]!["toolsListChanged"] == true;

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

    private static async ValueTask<ListToolsResult> ListAsync(BridgeLink link, ToolListChanges changes)
    {
        await link.RefreshAsync().ConfigureAwait(false);
        return new ListToolsResult { Tools = changes.Show() };
    }

    /// <param name="gone">The client has ended the input.</param>
    /// <param name="cancellationToken">The client has given up this request.</param>
    private static async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> request, BridgeLink link, ToolList tools,
        CancellationToken gone, CancellationToken cancellationToken)
    {
        // Neither text repeats what the client has sent. A call without parameters arrives as null.
        CallToolRequestParams? call = request.Params;
        if (tools.Find(call?.Name) is not { } tool)
            throw new McpProtocolException("Unbekanntes Werkzeug.", McpErrorCode.InvalidParams);
        if (tool.TryRead(call!.Arguments, out string? value))
        {
            using CancellationTokenSource limit = link.LimitAnswer(tool.Deadline);
            using var end = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, gone, cancellationToken);
            // A client may still know a tool that is gone from the list. Whether a connected bridge accepts it, the bridge says.
            if (tool.Needs is not null && (await link.DiagnoseAsync().ConfigureAwait(false)).Failure is { } failure)
                return Refuse(TextOf(failure.Code));
            CallToolResult result = await tool.Call(link, value, end.Token).ConfigureAwait(false);
            // A request that was given up gets no answer.
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }

        string text = TextOf(ErrorCode.InvalidArguments);
        string version = request.Server.NegotiatedProtocolVersion ?? NewestHandshake;
        if (McpErrorLayer.For(version, McpFault.InvalidArguments) == McpLayer.JsonRpcError)
            throw new McpProtocolException(text, McpErrorCode.InvalidParams);
        return Refuse(text);
    }

    private static string TextOf(ErrorCode code) => $"{ErrorCatalog.Get(code).WireName}: {ErrorCatalog.Get(code).Answer}";

    private static CallToolResult Refuse(string text) => new() { IsError = true, Content = [new TextContentBlock { Text = text }] };
}
