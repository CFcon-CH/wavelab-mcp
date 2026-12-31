namespace WaveLab.Mcp.Session.Setup;

public enum SetupOutcome
{
    /// <summary>First on purpose. The files do not show whether the setup is complete. The next start decides.</summary>
    Unknown,

    /// <summary>This session owns no bridge, or another setup is running. Nothing was examined or changed.</summary>
    NotAcquired,

    /// <summary>The folders are not empty or not readable. Nothing was changed.</summary>
    NotEmpty,

    /// <summary>No positive proof of a first installation. Nothing was changed.</summary>
    NotProven,

    /// <summary>Another bridge or WaveLab runs or cannot be excluded. Nothing was changed.</summary>
    SurroundingsNotClear,
    Declined,

    /// <summary>It has begun and is not complete. It is neither continued nor overwritten, the session stays blocked.</summary>
    Incomplete,
    Completed,
}
