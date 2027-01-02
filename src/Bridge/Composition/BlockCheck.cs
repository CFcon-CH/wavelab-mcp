namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Result of the check the user starts in the window. Only <see cref="Released"/> lifts the block.</summary>
public enum BlockCheck
{
    /// <summary>The journal does not allow the check. Nothing was examined.</summary>
    NotPossible,
    NothingOpen,

    /// <summary>The earlier order may still act, so nothing is compared.</summary>
    EndNotProven,

    /// <summary>The bridge that placed the order still runs, usually this one. Or its process number is in use.</summary>
    BridgeNotEnded,

    /// <summary>WaveLab or its helper program.</summary>
    WaveLabRunning,
    ProcessNumberInUse,
    ProcessesUnreadable,
    ComparisonNotAvailable,
    EffectNotProven,

    /// <summary>Proven, but not certainly stored. The journal decides after a restart.</summary>
    NotStored,
    Released,
}
