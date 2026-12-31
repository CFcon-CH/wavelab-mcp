using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Adapter.Tools;

/// <summary>Both tools only read what the bridge already knows. Neither places an order.</summary>
internal static class DiagnosticTools
{
    public static async Task<CallToolResult> StatusAsync(BridgeLink link)
    {
        var exchange = await link.AskAsync((connection, token) =>
            connection.RequestStatusAsync(new StatusRequest(Guid.NewGuid()), token)).ConfigureAwait(false);
        var answer = StatusAnswer.From(exchange);
        return Result(answer, answer.Connection, exchange.Report is { } report ? Summarize(report.Status) : null);
    }

    public static async Task<CallToolResult> DiagnosticsAsync(BridgeLink link)
    {
        var exchange = await link.AskAsync((connection, token) =>
            connection.RequestDiagnosticsAsync(new DiagnosticsRequest(Guid.NewGuid()), token)).ConfigureAwait(false);
        var answer = DiagnosticsAnswer.From(exchange);
        return Result(answer, answer.Connection, answer.SessionBlock.Value is { } block ? Summarize(block, answer.Capabilities) : null);
    }

    private static string Summarize(SessionStatus status)
    {
        string block = status.Block switch
        {
            BlockScope.None => "keine",
            BlockScope.Capability => "einzelne Funktionen",
            _ => "ganze Sitzung",
        };
        return $"WaveLab-Sitzung: {SessionStates.WireName(status.State)}, Befund {(long)status.Age.TotalSeconds} s alt. "
            + $"Wartende Aufträge: {status.QueueDepth}. Sperre: {block}. Bridge {status.Build.Version}, Plattform {status.Build.Platform}.";
    }

    private static string Summarize(BlockView session, IReadOnlyList<CapabilityView> capabilities) =>
        (session.Blocked ? $"Die Sitzung ist gesperrt. {session.Reason}" : "Die Sitzung ist nicht gesperrt.")
        + $" Gesperrte Funktionen: {capabilities.Count(capability => capability.Block.Blocked)} von {capabilities.Count}."
        + " Ein Versionsprofil gibt es noch nicht.";

    /// <param name="summary">Null without an admitted connection.</param>
    private static CallToolResult Result<TAnswer>(TAnswer answer, ConnectionView connection, string? summary)
    {
        var data = DiagnosticToolsJson.ToElement(answer);
        summary ??= $"{connection.Message} {connection.Hint} Angaben aus der Bridge sind nicht verfügbar.";
        return new CallToolResult
        {
            IsError = !connection.Verified,
            // The data as text too, for clients that do not read typed results.
            Content = [new TextContentBlock { Text = summary }, new TextContentBlock { Text = data.GetRawText() }],
            StructuredContent = data,
        };
    }
}
