using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Tests.Errors;

public sealed class PlatformErrorsTests
{
    // Literal values on purpose: they check the product constants against the documented HRESULTs.
    private const int CallRejected = unchecked((int)0x80010001);
    private const int RetryLater = unchecked((int)0x8001010A);
    private const int ServerUnavailable = unchecked((int)0x800706BA);
    private const int Disconnected = unchecked((int)0x80010108);
    private const int ServerFault = unchecked((int)0x80010105);
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private static readonly bool[] NotProvenAndProven = [false, true];

    [Fact]
    public void ConstantsMatchTheDocumentedValues() => Assert.Equal(
        [CallRejected, RetryLater, ServerUnavailable, Disconnected, ServerFault, AccessDenied, ClassNotRegistered],
        [PlatformErrors.CallRejected, PlatformErrors.RetryLater, PlatformErrors.ServerUnavailable, PlatformErrors.Disconnected,
            PlatformErrors.ServerFault, PlatformErrors.AccessDenied, PlatformErrors.ClassNotRegistered]);

    [Theory]
    [InlineData(CallRejected)]
    [InlineData(RetryLater)]
    public void ARefusalCountsAsNotExecutedOnlyForTheFirstCallWithBothProofs(int result) => Assert.All(AllEvidence(), evidence => Assert.Equal(
        evidence is { Position: CallPosition.First, CallNotExecuted: true, NoEarlierEffect: true } ? ErrorCode.NotDispatched : ErrorCode.OutcomeUnknown,
        PlatformErrors.Map(result, evidence)));

    [Theory]
    [InlineData(CallRejected, CallPosition.First, ErrorCode.NotDispatched)]
    [InlineData(CallRejected, CallPosition.Later, ErrorCode.OutcomeUnknown)]
    [InlineData(CallRejected, CallPosition.Unknown, ErrorCode.OutcomeUnknown)]
    [InlineData(RetryLater, CallPosition.First, ErrorCode.NotDispatched)]
    [InlineData(RetryLater, CallPosition.Later, ErrorCode.OutcomeUnknown)]
    [InlineData(RetryLater, CallPosition.Unknown, ErrorCode.OutcomeUnknown)]
    public void ALaterRefusalIsUnknownEvenAfterHarmlessCalls(int result, CallPosition position, ErrorCode expected) => Assert.Equal(
        expected, PlatformErrors.Map(result, new PlatformCallEvidence(CallStage.Invocation, position, CallNotExecuted: true, NoEarlierEffect: true)));

    [Fact]
    public void AnUnstatedPositionIsUnknown() => Assert.Equal(CallPosition.Unknown, default(PlatformCallEvidence).Position);

    [Theory]
    [InlineData(ServerUnavailable)]
    [InlineData(Disconnected)]
    [InlineData(ServerFault)]
    [InlineData(PlatformErrors.Success)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    [InlineData(unchecked((int)0x8001010B))]
    [InlineData(unchecked((int)0x80004005))]
    public void AnyOtherResultIsUnknownWhateverTheEvidence(int result) =>
        Assert.All(AllEvidence(), evidence => Assert.Equal(ErrorCode.OutcomeUnknown, PlatformErrors.Map(result, evidence)));

    [Fact]
    public void AccessDeniedIsADiagnosisOnlyDuringActivation() => Assert.All(AllEvidence(), evidence => Assert.Equal(
        evidence.Stage == CallStage.Activation ? ErrorCode.AccessDenied : ErrorCode.OutcomeUnknown,
        PlatformErrors.Map(AccessDenied, evidence)));

    [Fact]
    public void AMissingClassIsClearOnlyDuringActivationWithoutEarlierEffect() => Assert.All(AllEvidence(), evidence => Assert.Equal(
        evidence is { Stage: CallStage.Activation, NoEarlierEffect: true } ? ErrorCode.ClassNotRegistered : ErrorCode.OutcomeUnknown,
        PlatformErrors.Map(ClassNotRegistered, evidence)));

    [Theory]
    [InlineData(true, true, true, ErrorCode.StartFailed)]
    [InlineData(false, true, true, ErrorCode.OutcomeUnknown)]
    [InlineData(true, false, true, ErrorCode.OutcomeUnknown)]
    [InlineData(true, true, false, ErrorCode.OutcomeUnknown)]
    [InlineData(false, false, false, ErrorCode.OutcomeUnknown)]
    public void AnExpiredStartIsAPlainFailureOnlyWhenNothingCanFollow(bool returned, bool noLaterActivation, bool noOpenEffect, ErrorCode expected) =>
        Assert.Equal(expected, PlatformErrors.StartExpired(new StartEvidence(returned, noLaterActivation, noOpenEffect)));

    [Theory]
    [InlineData(true, true, ErrorCode.ResponseInvalid)]
    [InlineData(true, false, ErrorCode.OutcomeUnknown)]
    [InlineData(false, true, ErrorCode.OutcomeUnknown)]
    [InlineData(false, false, ErrorCode.OutcomeUnknown)]
    public void AnInvalidResponseNeedsAProvenAndRecordedEnd(bool ended, bool recorded, ErrorCode expected) =>
        Assert.Equal(expected, PlatformErrors.InvalidResponse(ended, recorded));

    private static IEnumerable<PlatformCallEvidence> AllEvidence() =>
        from stage in Enum.GetValues<CallStage>()
        from position in Enum.GetValues<CallPosition>()
        from notExecuted in NotProvenAndProven
        from noEarlierEffect in NotProvenAndProven
        select new PlatformCallEvidence(stage, position, notExecuted, noEarlierEffect);
}
