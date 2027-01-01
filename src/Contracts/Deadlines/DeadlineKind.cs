namespace WaveLab.Mcp.Contracts.Deadlines;

public enum DeadlineKind
{
    ClientCall,

    /// <summary>Answer to diagnostics, connect and check_ready.</summary>
    StatusAnswer,
    QueueWait,
    Execution,

    /// <summary>Checking, read-back and clean-up, including the platform calls they need.</summary>
    Verification,
    ClientBuffer,

    /// <summary>Activation and readiness. Runs asynchronously and is no part of a client call.</summary>
    TotalStart,

    /// <summary>A measurement as seen by the bridge. The earlier of the two measurement deadlines applies.</summary>
    MeasurementInBridge,

    /// <summary>The same measurement as seen by the adapter, including both ways.</summary>
    MeasurementInAdapter,
}
