using System.Text.Json;

namespace WaveLab.Mcp.Contracts.States;

/// <summary>What a change of state relies on. The default value proves nothing.</summary>
/// <param name="PredecessorSettled">Result of <see cref="OrderEvidence.AllowsDispatch"/> for the last order, start included.</param>
/// <param name="SuspendedFrom">The state a suspected dialog interrupted.</param>
/// <param name="StartCallReturned">The blocking platform call of the start has returned.</param>
public readonly record struct MoveEvidence(
    bool PredecessorSettled = false, SessionState? SuspendedFrom = null, bool StartCallReturned = false);

public static class SessionStates
{
    private static readonly HashSet<(SessionState From, SessionState To)> Moves =
    [
        (SessionState.Disconnected, SessionState.Connecting),
        (SessionState.Disconnected, SessionState.ReconciliationRequired),
        (SessionState.Connecting, SessionState.Ready),
        (SessionState.Connecting, SessionState.Disconnected),
        (SessionState.Connecting, SessionState.ConnectingBlocked),
        (SessionState.Connecting, SessionState.BlockedByDialogSuspected),
        (SessionState.Connecting, SessionState.ReconciliationRequired),
        (SessionState.ConnectingBlocked, SessionState.Connecting),
        (SessionState.ConnectingBlocked, SessionState.BlockedByDialogSuspected),
        (SessionState.ConnectingBlocked, SessionState.ReconciliationRequired),
        (SessionState.Ready, SessionState.Busy),
        (SessionState.Ready, SessionState.Recovering),
        (SessionState.Busy, SessionState.Ready),
        (SessionState.Busy, SessionState.Recovering),
        (SessionState.Busy, SessionState.BlockedByDialogSuspected),
        (SessionState.Busy, SessionState.ReconciliationRequired),
        (SessionState.BlockedByDialogSuspected, SessionState.Connecting),
        (SessionState.BlockedByDialogSuspected, SessionState.ConnectingBlocked),
        (SessionState.BlockedByDialogSuspected, SessionState.Busy),
        (SessionState.BlockedByDialogSuspected, SessionState.ReconciliationRequired),
        (SessionState.Recovering, SessionState.Disconnected),
        (SessionState.Recovering, SessionState.ReconciliationRequired),
        (SessionState.ReconciliationRequired, SessionState.Disconnected),
    ];

    /// <summary>
    /// Refuses every pair that is not listed. Ready and disconnected accept new work, so both need a settled
    /// predecessor. A blocked start goes on only after its call has returned. A new session generation is no
    /// evidence and therefore no input.
    /// </summary>
    public static bool CanMove(SessionState from, SessionState to, MoveEvidence evidence)
    {
        if (!Moves.Contains((from, to)))
            return false;
        if (to is SessionState.Ready or SessionState.Disconnected)
            return evidence.PredecessorSettled;
        if (from == SessionState.ConnectingBlocked && to == SessionState.Connecting)
            return evidence.StartCallReturned;
        return from != SessionState.BlockedByDialogSuspected
            || to == SessionState.ReconciliationRequired
            || to == evidence.SuspendedFrom;
    }

    public static string WireName(SessionState state) => JsonNamingPolicy.SnakeCaseLower.ConvertName(state.ToString());
}
