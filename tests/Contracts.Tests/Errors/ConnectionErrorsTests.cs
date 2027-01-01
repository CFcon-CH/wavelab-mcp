using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Contracts.Tests.Errors;

public sealed class ConnectionErrorsTests
{
    private static readonly Guid Sent = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Theory]
    [InlineData(ConnectionFinding.NoListener, ErrorCode.BridgeNotRunning)]
    [InlineData(ConnectionFinding.SilentUntilDeadline, ErrorCode.Disconnected)]
    [InlineData(ConnectionFinding.ClosedEarly, ErrorCode.Disconnected)]
    [InlineData(ConnectionFinding.InvalidReply, ErrorCode.Disconnected)]
    [InlineData(ConnectionFinding.ForeignListener, ErrorCode.PortInUse)]
    [InlineData(ConnectionFinding.CredentialRejected, ErrorCode.ClientNotAuthorized)]
    [InlineData(ConnectionFinding.VersionMismatch, ErrorCode.ProtocolMismatch)]
    public void EachFindingHasOneCodeAndKeepsItsReason(ConnectionFinding finding, ErrorCode expected)
    {
        ConnectionFailure failure = ConnectionErrors.BeforeFirstOrder(finding);

        Assert.Equal(expected, failure.Code);
        Assert.Equal(finding, failure.Reason);
        ErrorEntry entry = ErrorCatalog.Get(failure.Code);
        Assert.Equal((ErrorPhase.Connection, OrderEffect.None, BlockScope.None), (entry.Phase, entry.Effect, entry.Block));
    }

    [Fact]
    public void EveryFindingIsMapped() => Assert.All(Enum.GetValues<ConnectionFinding>(),
        finding => Assert.Equal(finding, ConnectionErrors.BeforeFirstOrder(finding).Reason));

    [Fact]
    public void LossBeforeAnAnswerIsUnknown() =>
        Assert.Equal(new OrderFailed(Sent, ErrorCode.OutcomeUnknown), ConnectionErrors.AfterSend(Sent, null));

    [Fact]
    public void AReceivedResultSurvivesTheLoss()
    {
        var result = new OrderCompleted(Sent, JsonElement.Parse("1"));

        Assert.Same(result, ConnectionErrors.AfterSend(Sent, result));
    }

    [Theory]
    [InlineData(ErrorCode.QueueFull)]
    [InlineData(ErrorCode.NotDispatched)]
    public void AProvenRefusalSurvivesTheLoss(ErrorCode code)
    {
        var refusal = new OrderFailed(Sent, code);

        Assert.Same(refusal, ConnectionErrors.AfterSend(Sent, refusal));
    }

    [Fact]
    public void AnAnswerToAnotherOrderProvesNothing() => Assert.Equal(new OrderFailed(Sent, ErrorCode.OutcomeUnknown),
        ConnectionErrors.AfterSend(Sent, new OrderFailed(Guid.Empty, ErrorCode.QueueFull)));

    [Fact]
    public void ALostMeasurementIsDisconnectedAndNeverUnknown()
    {
        var lost = new MeasurementFailed(Sent, new MeasurementFailure(ErrorCode.Disconnected, null));
        var busy = new MeasurementFailure(ErrorCode.MeasurementBusy, null);
        var answer = new MeasurementFailed(Sent, busy);

        Assert.Equal(lost, ConnectionErrors.AfterMeasurementSend(Sent, null));
        Assert.Equal(lost, ConnectionErrors.AfterMeasurementSend(Sent, new MeasurementFailed(Guid.Empty, busy)));
        Assert.Same(answer, ConnectionErrors.AfterMeasurementSend(Sent, answer));
    }
}
