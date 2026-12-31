using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Tests.Errors;

public sealed class FailureEventsTests
{
    public static TheoryData<FailureKind, ErrorPhase, ErrorCode> Expected => new()
    {
        { FailureKind.BusyNotExecuted, ErrorPhase.Execution, ErrorCode.NotDispatched },
        { FailureKind.BusyUnproven, ErrorPhase.Execution, ErrorCode.OutcomeUnknown },
        { FailureKind.RejectedNotExecuted, ErrorPhase.Execution, ErrorCode.NotDispatched },
        { FailureKind.RejectedUnproven, ErrorPhase.Execution, ErrorCode.OutcomeUnknown },
        { FailureKind.Unavailable, ErrorPhase.Execution, ErrorCode.OutcomeUnknown },
        { FailureKind.PlatformDisconnected, ErrorPhase.Execution, ErrorCode.OutcomeUnknown },
        { FailureKind.ServerFault, ErrorPhase.Execution, ErrorCode.OutcomeUnknown },
        { FailureKind.UnknownPlatformError, ErrorPhase.Execution, ErrorCode.OutcomeUnknown },
        { FailureKind.QueueWaitExpired, ErrorPhase.Queue, ErrorCode.ExpiredBeforeDispatch },
        { FailureKind.ExecutionExpired, ErrorPhase.Execution, ErrorCode.OutcomeUnknown },
        { FailureKind.VerificationExpired, ErrorPhase.Verification, ErrorCode.OutcomeUnknown },
        { FailureKind.StartExpiredSettled, ErrorPhase.Activation, ErrorCode.StartFailed },
        { FailureKind.StartExpiredUnsettled, ErrorPhase.Activation, ErrorCode.OutcomeUnknown },
        { FailureKind.CompletionNotRecorded, ErrorPhase.Verification, ErrorCode.OutcomeUnknown },
        { FailureKind.StdinEndBeforeDispatch, ErrorPhase.Queue, ErrorCode.NotDispatched },
        { FailureKind.StdinEndAfterDispatch, ErrorPhase.Retrieval, ErrorCode.ResultNotAvailable },
        { FailureKind.ClientLostBeforeDispatch, ErrorPhase.Queue, ErrorCode.NotDispatched },
        { FailureKind.ClientLostAfterDispatch, ErrorPhase.Retrieval, ErrorCode.ResultNotAvailable },
        { FailureKind.LateResult, ErrorPhase.Verification, ErrorCode.OutcomeUnknown },
    };

    [Theory]
    [MemberData(nameof(Expected))]
    public void EveryEventHasOnePhaseAndOneCode(FailureKind kind, ErrorPhase phase, ErrorCode code)
    {
        FailureEvent row = FailureEvents.Get(kind);

        Assert.Equal((kind, phase, code), (row.Kind, row.Phase, row.Code));
        Assert.Same(ErrorCatalog.Get(code), row.Error);
    }

    [Fact]
    public void NoEventIsMissing()
    {
        FailureKind[] kinds = Enum.GetValues<FailureKind>();

        Assert.Equal(kinds, FailureEvents.All.Select(row => row.Kind).Order());
        Assert.Equal(kinds, Expected.Select(row => (FailureKind)row[0]).Order());
    }

    [Theory]
    [InlineData(FailureKind.BusyNotExecuted, PlatformErrors.RetryLater, true)]
    [InlineData(FailureKind.BusyUnproven, PlatformErrors.RetryLater, false)]
    [InlineData(FailureKind.RejectedNotExecuted, PlatformErrors.CallRejected, true)]
    [InlineData(FailureKind.RejectedUnproven, PlatformErrors.CallRejected, false)]
    [InlineData(FailureKind.Unavailable, PlatformErrors.ServerUnavailable, true)]
    [InlineData(FailureKind.PlatformDisconnected, PlatformErrors.Disconnected, true)]
    [InlineData(FailureKind.ServerFault, PlatformErrors.ServerFault, true)]
    [InlineData(FailureKind.UnknownPlatformError, 42, true)]
    public void PlatformEventsAgreeWithThePlatformMapping(FailureKind kind, int result, bool proven) => Assert.Equal(
        FailureEvents.Get(kind).Code, PlatformErrors.Map(result, new PlatformCallEvidence(CallStage.Invocation, CallPosition.First, proven, proven)));

    [Fact]
    public void ExpiredStartsAgreeWithTheStartMapping()
    {
        Assert.Equal(FailureEvents.Get(FailureKind.StartExpiredSettled).Code,
            PlatformErrors.StartExpired(new StartEvidence(true, true, true)));
        Assert.Equal(FailureEvents.Get(FailureKind.StartExpiredUnsettled).Code, PlatformErrors.StartExpired(default));
    }
}
