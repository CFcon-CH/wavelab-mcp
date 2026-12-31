using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Contracts.Tests.States;

public sealed class SessionStatesTests
{
    private static readonly MoveEvidence Settled = new(PredecessorSettled: true, StartCallReturned: true);

    // Every allowed pair. The matrix tests below refuse all others.
    private static readonly (SessionState From, SessionState To)[] Allowed =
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

    public static TheoryData<SessionState, SessionState> Pairs
    {
        get
        {
            var pairs = new TheoryData<SessionState, SessionState>();
            foreach (SessionState from in Enum.GetValues<SessionState>())
                foreach (SessionState to in Enum.GetValues<SessionState>())
                    pairs.Add(from, to);
            return pairs;
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void OnlyListedMovesAreAllowed(SessionState from, SessionState to) => Assert.Equal(
        Allowed.Contains((from, to)), SessionStates.CanMove(from, to, Settled with { SuspendedFrom = to }));

    [Theory]
    [MemberData(nameof(Pairs))]
    public void WithoutASettledPredecessorNothingBecomesFree(SessionState from, SessionState to) => Assert.Equal(
        Allowed.Contains((from, to)) && to is not (SessionState.Ready or SessionState.Disconnected),
        SessionStates.CanMove(from, to, Settled with { PredecessorSettled = false, SuspendedFrom = to }));

    [Fact]
    public void ABlockedStartGoesOnOnlyAfterItsCallReturned()
    {
        MoveEvidence stillRunning = Settled with { StartCallReturned = false };

        Assert.False(SessionStates.CanMove(SessionState.ConnectingBlocked, SessionState.Connecting, default));
        Assert.False(SessionStates.CanMove(SessionState.ConnectingBlocked, SessionState.Connecting, stillRunning));
        Assert.True(SessionStates.CanMove(SessionState.ConnectingBlocked, SessionState.Connecting, new MoveEvidence(StartCallReturned: true)));
    }

    [Theory]
    [InlineData(SessionState.BlockedByDialogSuspected)]
    [InlineData(SessionState.ReconciliationRequired)]
    public void ABlockedStartCanStillBeDiagnosedAndReconciled(SessionState to) =>
        Assert.True(SessionStates.CanMove(SessionState.ConnectingBlocked, to, default));

    [Theory]
    [InlineData(SessionState.Connecting)]
    [InlineData(SessionState.ConnectingBlocked)]
    [InlineData(SessionState.Busy)]
    public void ASuspectedDialogReturnsOnlyToWhereItInterrupted(SessionState origin)
    {
        SessionState[] targets = [SessionState.Connecting, SessionState.ConnectingBlocked, SessionState.Busy];

        Assert.All(targets, target => Assert.Equal(target == origin,
            SessionStates.CanMove(SessionState.BlockedByDialogSuspected, target, Settled with { SuspendedFrom = origin })));
        Assert.False(SessionStates.CanMove(SessionState.BlockedByDialogSuspected, origin, Settled));
        Assert.True(SessionStates.CanMove(SessionState.BlockedByDialogSuspected, SessionState.ReconciliationRequired, default));
    }

    [Theory]
    [InlineData(SessionState.Disconnected, "disconnected")]
    [InlineData(SessionState.Connecting, "connecting")]
    [InlineData(SessionState.ConnectingBlocked, "connecting_blocked")]
    [InlineData(SessionState.Ready, "ready")]
    [InlineData(SessionState.Busy, "busy")]
    [InlineData(SessionState.BlockedByDialogSuspected, "blocked_by_dialog_suspected")]
    [InlineData(SessionState.Recovering, "recovering")]
    [InlineData(SessionState.ReconciliationRequired, "reconciliation_required")]
    public void StateNamesAreStable(SessionState state, string name) => Assert.Equal(name, SessionStates.WireName(state));
}
