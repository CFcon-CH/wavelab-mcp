namespace WaveLab.Mcp.Contracts.States;

/// <summary>The most an order can change. Fixed by the capability, never by the client.</summary>
public enum EffectClass
{
    None,

    /// <summary>Only the bridge's own helper document.</summary>
    HelperDocument,
    Montage,
    File,
}
