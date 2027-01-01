using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Tests.Errors;

public sealed class MeasurementFailureTests
{
    [Fact]
    public void ACodeTakesExactlyTheReasonsOfItsCatalogRow() => Assert.All(
        ErrorCatalog.All.Where(entry => entry is { Effect: OrderEffect.None, Block: BlockScope.None }), entry =>
        {
            ErrorReason?[] reasons = [null, .. Enum.GetValues<ErrorReason>()];
            ErrorReason?[] allowed = entry.Reasons.Count == 0 ? [null] : [.. entry.Reasons];

            Assert.All(allowed, reason => Assert.Equal((entry.Code, reason), Parts(new MeasurementFailure(entry.Code, reason))));
            Assert.All(reasons.Except(allowed), reason => Assert.Throws<ArgumentException>(nameof(reason),
                () => new MeasurementFailure(entry.Code, reason)));
        });

    [Theory]
    [InlineData(ErrorCode.OutcomeUnknown)]
    [InlineData(ErrorCode.PayloadTooLarge)]
    [InlineData(ErrorCode.PredecessorUnresolved)]
    [InlineData(ErrorCode.ProfileMismatch)]
    public void ACodeWithAnEffectOrABlockIsNoAnswerToAMeasurement(ErrorCode code) =>
        Assert.Throws<ArgumentException>(nameof(code), () => new MeasurementFailure(code, null));

    private static (ErrorCode, ErrorReason?) Parts(MeasurementFailure failure) => (failure.Code, failure.Reason);
}
