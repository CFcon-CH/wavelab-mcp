using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>What a platform call returned.</summary>
/// <param name="Result">Raw platform result, on Windows the HRESULT.</param>
/// <param name="Value">Returned truth value. A successful call with false is no readiness and no proof of an effect.</param>
/// <param name="Evidence">What the platform adapter can prove about a failed call.</param>
public sealed record PlatformReply(int Result, bool Value, PlatformCallEvidence Evidence)
{
    /// <summary>Null only for <see cref="PlatformErrors.Success"/>. Other success values are unknown results.</summary>
    public ErrorCode? Error => Result == PlatformErrors.Success ? null : PlatformErrors.Map(Result, Evidence);
}
