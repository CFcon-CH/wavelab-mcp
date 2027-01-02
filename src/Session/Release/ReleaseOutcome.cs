namespace WaveLab.Mcp.Session.Release;

public enum ReleaseOutcome
{
    /// <summary>The preconditions are missing, or a comparison is still running. Nothing was examined.</summary>
    NotAllowed,

    /// <summary>No comparison with WaveLab is implemented.</summary>
    NotAvailable,
    NotProven,

    /// <summary>The bridge that recorded the order may still run. Its number is in use, or the processes were not readable.</summary>
    BridgeEndNotProven,
    WaveLabRunning,

    /// <summary>The number of a recorded WaveLab is in use, perhaps by another program, or the processes were not readable.</summary>
    WaveLabEndNotProven,
    ProcessesUnreadable,

    /// <summary>The proof exists, but it is not certain that it was stored. The journal decides after a restart.</summary>
    ProvenNotStored,
    Stored,
}
