using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Adapter.Tools;

internal static class ConnectTools
{
    internal const string StartArgument = "allow_start";
    private const string ConnectName = "connect";
    private static readonly JsonElement StartInput = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new { allow_start = new { type = "boolean", description = "Darf WaveLab gestartet werden?" } },
        required = new[] { StartArgument },
        additionalProperties = false,
    });

    public static ToolEntry Connect() => new(
        ToolList.Describe<ConnectAnswer>(ConnectName, "WaveLab verbinden",
            "Nimmt einen Verbindungsauftrag an, wenn WaveLab gestartet werden darf. Wartet nicht auf die Bereitschaft.", StartInput, readOnly: false),
        CapabilityName.Connect, SendAsync)
    {
        Argument = StartArgument,
        BooleanArgument = true,
    };

    public static ToolEntry CheckReady(JsonElement noArguments) => new(
        ToolList.Describe<ReadyAnswer>("check_ready", "WaveLab-Bereitschaft",
            "Zeigt den letzten Bereitschaftsbefund. Prüft oder startet WaveLab nicht.", noArguments),
        CapabilityName.CheckReady, ReadAsync);

    private static async Task<CallToolResult> SendAsync(BridgeLink link, string? value, CancellationToken cancellationToken)
    {
        var request = new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), ConnectName,
            JsonSerializer.SerializeToElement(new { allow_start = value == "true" }));
        try
        {
            var exchange = await link.AskAsync<OrderAnswer>(async (connection, budget) =>
            {
                using var end = CancellationTokenSource.CreateLinkedTokenSource(budget, cancellationToken);
                return (await connection.SendOrderAsync(request, end.Token).ConfigureAwait(false), null);
            }).WaitAsync(cancellationToken).ConfigureAwait(false);
            return exchange.Report switch
            {
                OrderCompleted completed => Confirm(completed.Data),
                OrderFailed failed => Refuse(failed.Code),
                _ => Refuse(exchange.Failure!.Code),
            };
        }
        catch (OperationCanceledException)
        {
            // At the answer deadline the write might already have happened. Never send it again.
            return Refuse(ErrorCode.OutcomeUnknown);
        }
    }

    private static CallToolResult Confirm(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String)
            return Refuse(ErrorCode.OutcomeUnknown);
        return Show(DiagnosticToolsJson.ToElement(new ConnectAnswer(state.GetString()!)));
    }

    private static async Task<CallToolResult> ReadAsync(BridgeLink link, string? _, CancellationToken cancellationToken)
    {
        Exchange<DiagnosticsReport> exchange;
        try
        {
            exchange = await link.DiagnoseAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Refuse(ErrorCode.Disconnected);
        }

        if (exchange.Failure is { } failure)
            return Refuse(failure.Code);
        DiagnosticsReport report = exchange.Report!;
        if (report.Readiness is not { } finding || !report.Capabilities.Any(item => item.Name == CapabilityName.CheckReady && item.Released))
            return Refuse(ErrorCode.NotReady);
        var answer = new ReadyAnswer(finding.State, Math.Max(0, (long)(DateTimeOffset.UtcNow - finding.ObservedAt).TotalMilliseconds),
            finding.WaveLabVersion?.ToString(), finding.WaveLabVersion is not null,
            [.. report.Capabilities.Where(item => item.Released).Select(item => item.Name)],
            report.Capabilities.FirstOrDefault(item => item.Name == CapabilityName.Connect).Block?.Reason ?? report.SessionBlock?.Reason,
            finding.RefusalReason, finding.RefusalReason is { } reason ? ErrorCatalog.Get(reason).Answer : null);
        return Show(DiagnosticToolsJson.ToElement(answer));
    }

    private static CallToolResult Show(JsonElement data) => new()
    {
        IsError = false,
        Content = [new TextContentBlock { Text = data.GetRawText() }],
        StructuredContent = data,
    };

    private static CallToolResult Refuse(ErrorCode code)
    {
        var error = ErrorCatalog.Get(code);
        return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = $"{error.WireName}: {error.Answer}" }] };
    }

    private sealed record ConnectAnswer(string State);

    private sealed record ReadyAnswer(SessionState State, long AgeMs,
        [property: JsonPropertyName("wavelab_version")] string? WaveLabVersion, bool VersionVerified,
        IReadOnlyList<CapabilityName> Capabilities, ErrorCode? Block, ErrorCode? RefusalReason, string? RefusalMessage);
}