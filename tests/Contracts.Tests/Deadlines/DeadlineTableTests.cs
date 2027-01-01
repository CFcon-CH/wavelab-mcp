using WaveLab.Mcp.Contracts.Deadlines;

namespace WaveLab.Mcp.Contracts.Tests.Deadlines;

public sealed class DeadlineTableTests
{
    [Theory]
    [InlineData(DeadlineKind.ClientCall, 60)]
    [InlineData(DeadlineKind.StatusAnswer, 5)]
    [InlineData(DeadlineKind.QueueWait, 20)]
    [InlineData(DeadlineKind.Execution, 20)]
    [InlineData(DeadlineKind.Verification, 10)]
    [InlineData(DeadlineKind.ClientBuffer, 10)]
    [InlineData(DeadlineKind.TotalStart, 120)]
    [InlineData(DeadlineKind.MeasurementInBridge, 45)]
    [InlineData(DeadlineKind.MeasurementInAdapter, 50)]
    public void StartValuesAreTheDecidedOnes(DeadlineKind kind, int seconds)
    {
        DeadlineRow row = DeadlineTable.Get(kind);

        Assert.Equal((kind, TimeSpan.FromSeconds(seconds)), (row.Kind, row.Limit));
        Assert.False(string.IsNullOrWhiteSpace(row.StartsAt));
        Assert.False(string.IsNullOrWhiteSpace(row.EndsAt));
    }

    [Fact]
    public void EveryDeadlineHasARow() =>
        Assert.Equal(Enum.GetValues<DeadlineKind>(), DeadlineTable.All.Select(row => row.Kind).Order());

    [Fact]
    public void WaitingExecutionAndVerificationStayWithinFiftySeconds() =>
        Assert.InRange(DeadlineTable.WorkBudget, TimeSpan.Zero, TimeSpan.FromSeconds(50));

    [Fact]
    public void TheBufferFillsTheGapToTheClientDeadline() => Assert.Equal(DeadlineTable.Get(DeadlineKind.ClientCall).Limit,
        DeadlineTable.WorkBudget + DeadlineTable.Get(DeadlineKind.ClientBuffer).Limit);

    [Fact]
    public void AMeasurementEndsInTheBridgeThenInTheAdapterThenAtTheClient()
    {
        Assert.True(DeadlineTable.Get(DeadlineKind.MeasurementInBridge).Limit < DeadlineTable.Get(DeadlineKind.MeasurementInAdapter).Limit);
        Assert.True(DeadlineTable.Get(DeadlineKind.MeasurementInAdapter).Limit < DeadlineTable.Get(DeadlineKind.ClientCall).Limit);
    }

    [Fact]
    public void EachWorkStageBeginsWhereThePreviousOneEnds()
    {
        Assert.Equal(DeadlineTable.Get(DeadlineKind.QueueWait).EndsAt, DeadlineTable.Get(DeadlineKind.Execution).StartsAt);
        Assert.Equal(DeadlineTable.Get(DeadlineKind.Execution).EndsAt, DeadlineTable.Get(DeadlineKind.Verification).StartsAt);
    }
}
