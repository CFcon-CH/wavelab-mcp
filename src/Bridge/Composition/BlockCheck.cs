namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Result of the check the user starts in the window. Only <see cref="Released"/> lifts the block.</summary>
public enum BlockCheck
{
    /// <summary>The journal does not allow the check. Nothing was examined.</summary>
    NotPossible,
    NothingOpen,

    /// <summary>The earlier order may still act, so nothing is compared.</summary>
    EndNotProven,
    ComparisonNotAvailable,
    EffectNotProven,

    /// <summary>Proven, but not certainly stored. The journal decides after a restart.</summary>
    NotStored,
    Released,
}
