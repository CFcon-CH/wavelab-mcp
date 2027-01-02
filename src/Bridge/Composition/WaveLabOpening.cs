namespace WaveLab.Mcp.Bridge.Composition;

public enum WaveLabOpening
{
    Unavailable,
    CanOpen,
    Starting,
    Connected,
    Closed,
    RestartRequired,
    ReleaseUnconfirmed,
    Blocked,
    Unknown,
    ConnectedHidden,
}

public enum WaveLabQuit { Allowed, KeepRunning, OfferEmergencyExit }
