using System.Text.Json;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Adapter.Tools;

/// <param name="Needs">Visible only while the bridge releases this capability. Null: always visible.</param>
/// <param name="Call">Gets the argument, if the tool has one, and a token that ends with the deadline, the request or the client.</param>
internal sealed record ToolEntry(Tool Tool, CapabilityName? Needs, Func<BridgeLink, string?, CancellationToken, Task<CallToolResult>> Call)
{
    /// <summary>Name of the one required argument. Null: the tool takes no arguments.</summary>
    public string? Argument { get; init; }

    public bool BooleanArgument { get; init; }

    public DeadlineKind Deadline { get; init; } = DeadlineKind.StatusAnswer;

    /// <summary>False if the arguments do not match the input schema.</summary>
    public bool TryRead(IDictionary<string, JsonElement>? arguments, out string? value)
    {
        value = null;
        if (Argument is null)
            return arguments is not { Count: > 0 };
        if (arguments is not { Count: 1 } || !arguments.TryGetValue(Argument, out JsonElement given))
            return false;
        if (BooleanArgument)
        {
            if (given.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return false;
            value = given.GetRawText();
            return true;
        }
        if (given.ValueKind != JsonValueKind.String)
            return false;
        value = given.GetString();
        return true;
    }
}

/// <summary>Every tool this adapter knows. Status and diagnostics are always visible, a further one only with its release.</summary>
internal sealed class ToolList(params ToolEntry[] further)
{
    private static readonly JsonElement NoArguments =
        JsonSerializer.SerializeToElement(new { type = "object", properties = new { }, additionalProperties = false });

    private static readonly ToolEntry[] Diagnosis =
    [
        new(Describe<StatusAnswer>("wavelab_status", "WaveLab-Status",
            "Zeigt den letzten bekannten Zustand der WaveLab-Sitzung, die Warteschlange, eine Sperre und die Bridge. Startet nichts.", NoArguments),
            null, (link, _, _) => DiagnosticTools.StatusAsync(link)),
        new(Describe<DiagnosticsAnswer>("diagnostics", "WaveLab-Diagnose",
            "Zeigt, welche Funktionen gesperrt sind, und den Grund jeder Sperre. Startet nichts.", NoArguments),
            null, (link, _, _) => DiagnosticTools.DiagnosticsAsync(link)),
    ];

    private readonly ToolEntry[] entries = [.. Diagnosis, .. further];

    public static ToolList Product { get; } = new(MeasureLoudness.Create(), ConnectTools.Connect(), ConnectTools.CheckReady(NoArguments));

    public bool CanChange => Array.Exists(entries, entry => entry.Needs is not null);

    public IList<Tool> Visible(IReadOnlyList<CapabilityName> released) =>
        [.. entries.Where(entry => entry.Needs is not { } needed || released.Contains(needed)).Select(entry => entry.Tool)];

    public ToolEntry? Find(string? name) => Array.Find(entries, entry => entry.Tool.Name == name);

    /// <summary>A tool that reaches nothing outside this computer.</summary>
    internal static Tool Describe<TAnswer>(string name, string title, string description, JsonElement input, bool readOnly = true) => new()
    {
        Name = name,
        Title = title,
        Description = description,
        InputSchema = input,
        OutputSchema = DiagnosticToolsJson.SchemaOf<TAnswer>(),
        Annotations = new ToolAnnotations { ReadOnlyHint = readOnly, OpenWorldHint = false },
    };
}
