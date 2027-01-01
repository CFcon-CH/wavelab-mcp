using System.Text.Json;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Adapter.Tools;

/// <param name="Needs">Visible only while the bridge releases this capability. Null: always visible.</param>
internal sealed record ToolEntry(Tool Tool, CapabilityName? Needs, Func<BridgeLink, Task<CallToolResult>> Call);

/// <summary>Every tool this adapter knows. Status and diagnostics are always visible, a further one only with its release.</summary>
internal sealed class ToolList(params ToolEntry[] further)
{
    private static readonly JsonElement NoArguments =
        JsonSerializer.SerializeToElement(new { type = "object", properties = new { }, additionalProperties = false });

    private static readonly ToolEntry[] Diagnosis =
    [
        new(Describe<StatusAnswer>("wavelab_status", "WaveLab-Status",
            "Zeigt den letzten bekannten Zustand der WaveLab-Sitzung, die Warteschlange, eine Sperre und die Bridge. Startet nichts."),
            null, DiagnosticTools.StatusAsync),
        new(Describe<DiagnosticsAnswer>("diagnostics", "WaveLab-Diagnose",
            "Zeigt, welche Funktionen gesperrt sind, und den Grund jeder Sperre. Startet nichts."),
            null, DiagnosticTools.DiagnosticsAsync),
    ];

    private readonly ToolEntry[] entries = [.. Diagnosis, .. further];

    /// <summary>There is no further tool yet.</summary>
    public static ToolList Product { get; } = new();

    public bool CanChange => Array.Exists(entries, entry => entry.Needs is not null);

    public IList<Tool> Visible(IReadOnlyList<CapabilityName> released) =>
        [.. entries.Where(entry => entry.Needs is not { } needed || released.Contains(needed)).Select(entry => entry.Tool)];

    public ToolEntry? Find(string? name) => Array.Find(entries, entry => entry.Tool.Name == name);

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
