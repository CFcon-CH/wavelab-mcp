namespace WaveLab.Mcp.Contracts.States;

public enum SessionState
{
    Disconnected,
    Connecting,

    /// <summary>A platform call of the start has not returned. No second call is made.</summary>
    ConnectingBlocked,
    Ready,
    Busy,

    /// <summary>A modal dialog is suspected. It is reported and never closed automatically.</summary>
    BlockedByDialogSuspected,

    /// <summary>A lost connection is being examined.</summary>
    Recovering,

    /// <summary>An order is unsettled. Also the state after a start that finds an open journal entry.</summary>
    ReconciliationRequired,
}
