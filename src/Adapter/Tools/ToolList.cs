using System.Text.Json;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Adapter.Host;

namespace WaveLab.Mcp.Adapter.Tools;

/// <summary>The fixed list of tools, the same with and without a bridge.</summary>
internal static class ToolList
{
    private static readonly JsonElement NoArguments =
        JsonSerializer.SerializeToElement(new { type = "object", properties = new { }, additionalProperties = false });

    private static readonly (Tool Tool, Func<BridgeLink, Task<CallToolResult>> Call)[] Entries =
    [
        (Describe<StatusAnswer>("wavelab_status", "WaveLab-Status",
            "Zeigt den letzten bekannten Zustand der WaveLab-Sitzung, die Warteschlange, eine Sperre und die Bridge. Startet nichts."),
            DiagnosticTools.StatusAsync),
        (Describe<DiagnosticsAnswer>("diagnostics", "WaveLab-Diagnose",
            "Zeigt, welche Funktionen gesperrt sind, und den Grund jeder Sperre. Startet nichts."),
            DiagnosticTools.DiagnosticsAsync),
    ];

    public static IList<Tool> Tools { get; } = [.. Entries.Select(entry => entry.Tool)];

    public static Func<BridgeLink, Task<CallToolResult>>? Find(string? name) =>
        Array.Find(Entries, entry => entry.Tool.Name == name).Call;

    private static Tool Describe<TAnswer>(string name, string title, string description) => new()
    {
        Name = name,
        Title = title,
        Description = description,
        InputSchema = NoArguments,
        OutputSchema = DiagnosticToolsJson.SchemaOf<TAnswer>(),
        Annotations = new ToolAnnotations { ReadOnlyHint = true, OpenWorldHint = false },
    };
}
