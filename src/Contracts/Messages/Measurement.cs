using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Messages;

/// <summary>
/// Asks for the loudness of one saved file. It is no order: no queue, no journal, no effect. A path that does not fit
/// into a message is not sent and answered with <see cref="ErrorCode.InvalidArguments"/>.
/// </summary>
public sealed record MeasurementRequest(Guid CorrelationId, string Path) : BridgeMessage;

/// <summary>The one clear answer to a measurement. It never repeats the path.</summary>
public abstract record MeasurementAnswer(Guid CorrelationId) : BridgeMessage;

public sealed record MeasurementCompleted(Guid CorrelationId, LoudnessMeasurement Result) : MeasurementAnswer(CorrelationId);

public sealed record MeasurementFailed(Guid CorrelationId, MeasurementFailure Failure) : MeasurementAnswer(CorrelationId);

/// <summary>Levels in LUFS, the range in LU, the peak in dBTP.</summary>
/// <param name="Method">Editions of the standards and version of the meter.</param>
public sealed record LoudnessMeasurement(LoudnessReading Integrated, LoudnessReading MaxShortTerm, LoudnessReading MaxMomentary,
    LoudnessReading Range, LoudnessReading MaxTruePeak, TimeSpan Duration, int SampleRate, int Channels, SampleFormat SampleFormat,
    string Method);

public enum SampleFormat
{
    Pcm16,
    Pcm24,
    Pcm32,
    Float32,
    Float64,
}

public enum MissingReason
{
    TooShort,
    Silent,
    BelowGate,
}

/// <summary>Either a finite value, not rounded, or the one reason why there is none.</summary>
public sealed record LoudnessReading
{
    /// <exception cref="ArgumentException">Both, neither, or a value that is not finite.</exception>
    public LoudnessReading(double? value, MissingReason? missing)
    {
        if (value.HasValue == missing.HasValue || !double.IsFinite(value.GetValueOrDefault()))
            throw new ArgumentException("Either a finite value or a reason is needed.", nameof(value));
        Value = value;
        Missing = missing;
    }

    public double? Value { get; }

    public MissingReason? Missing { get; }
}
