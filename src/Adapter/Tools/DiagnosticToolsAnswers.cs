using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Adapter.Tools;

internal enum Availability
{
    /// <summary>First on purpose: a value nobody set must never read as a finding.</summary>
    NotAvailable,
    Available,

    /// <summary>The bridge has no such information yet.</summary>
    NotImplemented,
}

/// <summary>One statement of the bridge. Without a value it says so instead of showing a substitute.</summary>
internal sealed record Reading<T>(Availability Availability, T Value);

internal static class Reading
{
    public static Reading<T> Of<T>(T value) => new(value is null ? Availability.NotAvailable : Availability.Available, value);
}

/// <summary>The adapter's own finding. Everything else in an answer comes from the bridge.</summary>
/// <param name="AgeMs">Time since this finding.</param>
internal sealed record ConnectionView(bool Verified, ErrorCode? Code, ConnectionFinding? Reason, string? Message, string? Hint, long AgeMs)
{
    public static ConnectionView From<T>(Exchange<T> exchange) where T : class
    {
        if (exchange.Failure is not { } failure)
            return new ConnectionView(true, null, null, null, null, 0);
        string hint = exchange.Retrying
            ? "Der Adapter versucht es noch einige Sekunden lang erneut."
            : "Der Adapter versucht es nicht mehr von selbst. Danach bitte den MCP-Server im Client neu starten.";
        return new ConnectionView(false, failure.Code, failure.Reason, ErrorCatalog.Get(failure.Code).Answer, hint,
            (long)exchange.Age.TotalMilliseconds);
    }
}

internal sealed record StatusAnswer(ConnectionView Connection, Reading<SessionState?> State, Reading<long?> StateAgeMs,
    Reading<long?> SessionGeneration, Reading<int?> QueueDepth, Reading<bool?> Blocked, Reading<BlockScope?> BlockScope,
    Reading<string?> Platform, Reading<string?> BridgeVersion)
{
    public static StatusAnswer From(Exchange<StatusReport> exchange)
    {
        var connection = ConnectionView.From(exchange);
        if (exchange.Report?.Status is not { } status)
        {
            return new StatusAnswer(connection, Reading.Of<SessionState?>(null), Reading.Of<long?>(null), Reading.Of<long?>(null),
                Reading.Of<int?>(null), Reading.Of<bool?>(null), Reading.Of<BlockScope?>(null), Reading.Of<string?>(null), Reading.Of<string?>(null));
        }
        return new StatusAnswer(connection, Reading.Of<SessionState?>(status.State), Reading.Of<long?>((long)status.Age.TotalMilliseconds),
            Reading.Of<long?>(status.Generation), Reading.Of<int?>(status.QueueDepth),
            Reading.Of<bool?>(status.Block != Contracts.Errors.BlockScope.None), Reading.Of<BlockScope?>(status.Block),
            Reading.Of<string?>(status.Build.Platform), Reading.Of<string?>(status.Build.Version));
    }
}

/// <param name="Code">Null with a block: there is no code for its reason.</param>
internal sealed record BlockView(bool Blocked, ErrorCode? Code, string? Reason)
{
    public static BlockView From(BlockFinding? finding, string withoutCode)
    {
        if (finding is null)
            return new BlockView(false, null, null);
        return finding.Reason is { } code ? Because(code) : new BlockView(true, null, withoutCode);
    }

    public static BlockView Because(ErrorCode code) => new(true, code, ErrorCatalog.Get(code).Answer);
}

internal sealed record CapabilityView(CapabilityName Name, BlockView Block);

internal sealed record DiagnosticsAnswer(ConnectionView Connection, Reading<string?> VersionProfile, Reading<BlockView?> SessionBlock,
    IReadOnlyList<CapabilityView> Capabilities, Reading<StartProofFinding?> StartProof)
{
    public static DiagnosticsAnswer From(Exchange<DiagnosticsReport> exchange)
    {
        var connection = ConnectionView.From(exchange);
        if (exchange.Report is not { } report)
        {
            var unreachable = BlockView.Because(exchange.Failure!.Code);
            return new DiagnosticsAnswer(connection, Reading.Of<string?>(null), Reading.Of<BlockView?>(null),
                [.. Enum.GetValues<CapabilityName>().Select(name => new CapabilityView(name, unreachable))], Reading.Of<StartProofFinding?>(null));
        }
        var block = BlockView.From(report.SessionBlock, "Der Grund ist noch nicht verfügbar.");
        return new DiagnosticsAnswer(connection, new Reading<string?>(Availability.NotImplemented, null), Reading.Of<BlockView?>(block),
            [.. report.Capabilities.Select(finding =>
                new CapabilityView(finding.Name, BlockView.From(finding.Block, "Diese Funktion gibt es noch nicht.")))],
            Reading.Of(report.Readiness?.StartProof));
    }
}

/// <summary>JSON form of the answers and the schema that belongs to it.</summary>
internal static class DiagnosticToolsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    public static JsonElement ToElement<T>(T answer) => JsonSerializer.SerializeToElement(answer, Options);

    public static JsonElement SchemaOf<T>() => JsonSerializer.SerializeToElement(
        Options.GetJsonSchemaAsNode(typeof(T), new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true }));
}
