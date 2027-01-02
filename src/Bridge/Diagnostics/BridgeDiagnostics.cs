using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Diagnostics;

/// <summary>
/// Answers both diagnostic requests without submitting orders or calling COM. The status source also checks retained
/// process evidence before reporting readiness.
/// </summary>
/// <param name="permits">
/// Capabilities whose orders the permission check at handoff lets pass. Null: none. The slice that brings a permission sets both.
/// </param>
/// <param name="readReadiness">Reads an existing observation only. Null: not available.</param>
public sealed class BridgeDiagnostics(IStatusSource status, IJournal journal, ICapabilityRegistry capabilities,
    Func<CapabilityName, bool>? permits = null, Func<ReadinessFinding?>? readReadiness = null)
{
    public StatusReport Answer(StatusRequest request) => new(request.CorrelationId, status.Read());

    public DiagnosticsReport Answer(DiagnosticsRequest request)
    {
        // The status decides: while an order runs, the journal reports its open entry, which is no block.
        BlockFinding? session = status.Read().Block == BlockScope.Session ? new BlockFinding(journal.FindBlock()) : null;
        // Read readiness before capability blocks: a terminal observation already published its refusal.
        var readiness = readReadiness?.Invoke();
        return new DiagnosticsReport(request.CorrelationId, session, [.. Enum.GetValues<CapabilityName>().Select(name => Find(name, session is null))])
        {
            Readiness = readiness,
        };
    }

    private CapabilityFinding Find(CapabilityName name, bool sessionFree)
    {
        // Readiness is a status read, not an order. An unsettled start must remain observable.
        if (name == CapabilityName.CheckReady && readReadiness is not null && permits?.Invoke(name) == true)
            return new CapabilityFinding(name, null, true);
        if (capabilities.Find(JsonNamingPolicy.SnakeCaseLower.ConvertName(name.ToString())) is not { } capability)
            return new CapabilityFinding(name, new BlockFinding(null), false);
        if (capability.Block is { } reason)
            return new CapabilityFinding(name, new BlockFinding(reason), false);
        return new CapabilityFinding(name, null, sessionFree && permits is not null && permits(name));
    }
}
