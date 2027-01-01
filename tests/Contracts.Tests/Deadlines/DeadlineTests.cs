using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Contracts.Tests.Deadlines;

public sealed class DeadlineTests
{
    private static readonly TimeSpan OneMillisecond = TimeSpan.FromMilliseconds(1);

    [Theory]
    [InlineData(DeadlineKind.ClientCall)]
    [InlineData(DeadlineKind.StatusAnswer)]
    [InlineData(DeadlineKind.QueueWait)]
    [InlineData(DeadlineKind.Execution)]
    [InlineData(DeadlineKind.Verification)]
    [InlineData(DeadlineKind.ClientBuffer)]
    [InlineData(DeadlineKind.TotalStart)]
    [InlineData(DeadlineKind.MeasurementInBridge)]
    [InlineData(DeadlineKind.MeasurementInAdapter)]
    public void ExpiresExactlyAtItsEnd(DeadlineKind kind)
    {
        var clock = new ManualClock();
        var deadline = new Deadline(kind, clock);

        Assert.False(deadline.IsExpired);
        clock.Advance(DeadlineTable.Get(kind).Limit - OneMillisecond);
        Assert.False(deadline.IsExpired);
        clock.Advance(OneMillisecond);
        Assert.True(deadline.IsExpired);
        clock.Advance(OneMillisecond);
        Assert.True(deadline.IsExpired);
        Assert.Equal(kind, deadline.Kind);
    }

    [Fact]
    public void ARunningStartDoesNotExtendAnAnswer()
    {
        var clock = new ManualClock();
        var start = new Deadline(DeadlineKind.TotalStart, clock);
        clock.Advance(TimeSpan.FromSeconds(60));
        var answer = new Deadline(DeadlineKind.StatusAnswer, clock);

        clock.Advance(TimeSpan.FromSeconds(5));

        Assert.True(answer.IsExpired);
        Assert.False(start.IsExpired);
        clock.Advance(TimeSpan.FromSeconds(55));
        Assert.True(start.IsExpired);
    }
}
