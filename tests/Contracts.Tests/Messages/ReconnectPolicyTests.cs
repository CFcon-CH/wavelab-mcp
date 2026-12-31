using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Contracts.Tests.Messages;

public sealed class ReconnectPolicyTests
{
    [Theory]
    [InlineData(ConnectionFinding.NoListener)]
    [InlineData(ConnectionFinding.SilentUntilDeadline)]
    [InlineData(ConnectionFinding.ClosedEarly)]
    [InlineData(ConnectionFinding.InvalidReply)]
    public void ASeriesHasFiveAttemptsWithGrowingPauses(ConnectionFinding finding)
    {
        ConnectionFailure failure = ConnectionErrors.BeforeFirstOrder(finding);

        var pauses = Enumerable.Range(1, 6).Select(attempts => ReconnectPolicy.PauseAfter(attempts, failure)?.TotalMilliseconds);

        Assert.Equal([500, 1000, 2000, 4000, null, null], pauses);
        Assert.Equal(5, ReconnectPolicy.MaxAttempts);
    }

    [Theory]
    [InlineData(ConnectionFinding.ForeignListener)]
    [InlineData(ConnectionFinding.CredentialRejected)]
    [InlineData(ConnectionFinding.VersionMismatch)]
    public void AClearRefusalEndsTheSeries(ConnectionFinding finding) =>
        Assert.Null(ReconnectPolicy.PauseAfter(1, ConnectionErrors.BeforeFirstOrder(finding)));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void APauseNeedsACompletedAttempt(int attempts) => Assert.Throws<ArgumentOutOfRangeException>(
        () => ReconnectPolicy.PauseAfter(attempts, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.NoListener)));

    [Fact]
    public void ASeriesIsBounded()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), ReconnectPolicy.AttemptLimit);
        Assert.Equal(TimeSpan.FromSeconds(22.5), ReconnectPolicy.MaxDuration);
    }
}
