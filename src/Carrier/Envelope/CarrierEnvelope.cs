using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Envelope;

/// <summary>Correlation captured by the caller, never inferred from the candidate carrier.</summary>
public sealed record ResponseContext(Guid RequestId, long SessionGeneration, string Operation, string Phase);

/// <summary>A validated envelope. Exactly one of Payload and Error is set.</summary>
public sealed record CarrierEnvelope(ResponseContext Context, JsonElement Payload, ErrorCode? Error);
