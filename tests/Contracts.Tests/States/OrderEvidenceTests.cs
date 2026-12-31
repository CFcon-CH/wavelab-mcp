using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Contracts.Tests.States;

public sealed class OrderEvidenceTests
{
    private static readonly SessionProof Valid = new(JournalValid: true, OwnershipValid: true);

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, true, false)]
    public void OnlyFullEvidenceAllowsDispatch(bool ended, bool effect, bool dispatch, bool reconciliation)
    {
        var evidence = new OrderEvidence(ended, effect);

        Assert.Equal(dispatch, evidence.AllowsDispatch(Valid));
        Assert.Equal(reconciliation, evidence.AllowsReconciliation(Valid, requestedInBridgeApp: true));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void WithoutJournalOrOwnershipNothingIsAllowed(bool journal, bool ownership)
    {
        var session = new SessionProof(journal, ownership);

        Assert.False(new OrderEvidence(true, true).AllowsDispatch(session));
        Assert.False(new OrderEvidence(true, false).AllowsReconciliation(session, requestedInBridgeApp: true));
    }

    [Fact]
    public void ReconciliationNeedsAnExplicitRequest() =>
        Assert.False(new OrderEvidence(true, false).AllowsReconciliation(Valid, requestedInBridgeApp: false));

    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(true, 1, true)]
    public async Task OnlyAnAllowedReconciliationCanFreeTheSession(bool ended, int calls, bool released)
    {
        var reconciliation = new FakeReconciliation { IsAvailable = true, EffectProven = true };
        var evidence = new OrderEvidence(ended, EffectProven: false);

        if (evidence.AllowsReconciliation(Valid, requestedInBridgeApp: true))
            evidence = evidence with { EffectProven = await reconciliation.ProveEffectAsync(PortValuesTests.Entry) };

        Assert.Equal(calls, reconciliation.Calls);
        Assert.Equal(released, SessionStates.CanMove(SessionState.ReconciliationRequired, SessionState.Disconnected,
            new MoveEvidence(evidence.AllowsDispatch(Valid))));
    }
}
