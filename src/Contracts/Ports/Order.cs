using System.Text.Json;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>An accepted order.</summary>
/// <param name="RequestId">Belongs to exactly one attempt and is assigned by the bridge.</param>
/// <param name="OperationId">Stays the same when the client delivers the same order again. It grants no access.</param>
/// <param name="ConnectionId">The authenticated connection that placed the order. Only it can fetch the result.</param>
public sealed record Order(Guid RequestId, Guid OperationId, Guid ConnectionId, long Generation, string Capability, EffectClass Effect,
    JsonElement Arguments);
