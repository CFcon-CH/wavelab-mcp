using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Adapter.Tools;

/// <summary>What the tool returns. Each level has either a value or the one reason why there is none.</summary>
internal sealed record MeasureLoudnessAnswer(LoudnessReading IntegratedLufs, LoudnessReading MaxShortTermLufs, LoudnessReading MaxMomentaryLufs,
    LoudnessReading LoudnessRangeLu, LoudnessReading MaxTruePeakDbtp, long DurationMs, int SampleRateHz, int Channels,
    SampleFormat SampleFormat, string Method)
{
    public static MeasureLoudnessAnswer From(LoudnessMeasurement result) => new(result.Integrated, result.MaxShortTerm, result.MaxMomentary,
        result.Range, result.MaxTruePeak, (long)result.Duration.TotalMilliseconds, result.SampleRate, result.Channels, result.SampleFormat,
        result.Method);
}
