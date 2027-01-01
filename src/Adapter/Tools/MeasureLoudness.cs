using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Adapter.Tools;

/// <summary>Lets the bridge measure one saved file. The adapter itself never touches the file, and no answer repeats the path.</summary>
internal static class MeasureLoudness
{
    public const string Name = "measure_loudness";
    private const string PathArgument = "path";
    private static readonly string[] Required = [PathArgument];

    private static readonly JsonElement Input = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            path = new
            {
                type = "string",
                description = "Vollständiger lokaler Pfad einer WAV-Datei. Sie muss in dem Ordner liegen, der in der Bridge-App gewählt ist.",
            },
        },
        required = Required,
        additionalProperties = false,
    });

    public static ToolEntry Create() => new(
        ToolList.Describe<MeasureLoudnessAnswer>(Name, "Lautheit messen",
            "Misst eine gespeicherte WAV-Datei nach BS.1770: integrierte Lautheit, Maximum Short-term und Momentary, Lautheitsumfang und "
            + "True Peak. Mono und Stereo. Liest nur, ändert nichts und braucht WaveLab nicht.", Input),
        CapabilityName.MeasureLoudness, CallAsync)
    {
        Argument = PathArgument,
        Deadline = DeadlineKind.MeasurementInAdapter,
    };

    private static async Task<CallToolResult> CallAsync(BridgeLink link, string? path, CancellationToken cancellationToken)
    {
        MeasurementAnswer answer = await link.MeasureAsync(path!, cancellationToken).ConfigureAwait(false);
        return answer is MeasurementCompleted completed ? Show(completed.Result) : Refuse(((MeasurementFailed)answer).Failure);
    }

    private static CallToolResult Show(LoudnessMeasurement result)
    {
        JsonElement data = DiagnosticToolsJson.ToElement(MeasureLoudnessAnswer.From(result));
        string summary = string.Join(", ", Describe("Integriert", result.Integrated, "LUFS"),
            Describe("Maximum Short-term", result.MaxShortTerm, "LUFS"), Describe("Maximum Momentary", result.MaxMomentary, "LUFS"),
            Describe("Lautheitsumfang", result.Range, "LU"), Describe("True Peak", result.MaxTruePeak, "dBTP"));
        return new CallToolResult
        {
            IsError = false,
            // The data as text too, for clients that do not read typed results.
            Content = [new TextContentBlock { Text = summary + "." }, new TextContentBlock { Text = data.GetRawText() }],
            StructuredContent = data,
        };
    }

    private static string Describe(string name, LoudnessReading reading, string unit)
    {
        if (reading.Value is { } value)
            return string.Create(CultureInfo.InvariantCulture, $"{name} {value:0.0} {unit}");
        string reason = reading.Missing switch
        {
            MissingReason.TooShort => "zu kurz",
            MissingReason.Silent => "nur Stille",
            _ => "unter der Messschwelle",
        };
        return $"{name} ohne Wert ({reason})";
    }

    private static CallToolResult Refuse(MeasurementFailure failure)
    {
        ErrorEntry entry = ErrorCatalog.Get(failure.Code);
        string reason = failure.Reason is { } stated ? $" ({JsonNamingPolicy.SnakeCaseLower.ConvertName(stated.ToString())})" : "";
        return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = $"{entry.WireName}{reason}: {entry.Answer}" }] };
    }
}
