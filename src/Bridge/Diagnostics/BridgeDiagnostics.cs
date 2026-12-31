using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Diagnostics;

/// <summary>
/// Answers both diagnostic requests from what the bridge already knows. It has no access to the platform, uses no queue
/// and reads no order data.
/// </summary>
public sealed class BridgeDiagnostics(IStatusSource status, IJournal journal, ICapabilityRegistry capabilities)
{
    public StatusReport Answer(StatusRequest request) => new(request.CorrelationId, status.Read());

    public DiagnosticsReport Answer(DiagnosticsRequest request)
    {
        // The status decides: while an order runs, the journal reports its open entry, which is no block.
        BlockFinding? session = status.Read().Block == BlockScope.Session ? new BlockFinding(journal.FindBlock()) : null;
        return new DiagnosticsReport(request.CorrelationId, session, [.. Enum.GetValues<CapabilityName>().Select(Find)]);
    }

    private CapabilityFinding Find(CapabilityName name)
    {
        if (capabilities.Find(JsonNamingPolicy.SnakeCaseLower.ConvertName(name.ToString())) is not { } capability)
            return new CapabilityFinding(name, new BlockFinding(null));
        return new CapabilityFinding(name, capability.Block is { } reason ? new BlockFinding(reason) : null);
    }
}
