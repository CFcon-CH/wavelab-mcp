using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Bridge.Loudness.Meter;

public sealed record LoudnessResult(LoudnessValue Integrated, LoudnessValue MaxMomentary,
    LoudnessValue MaxShortTerm, LoudnessValue Range, LoudnessValue TruePeak, LoudnessSource Source);

public readonly record struct LoudnessSource(TimeSpan Duration, int SampleRate, int Channels, SampleFormat SampleFormat);

public readonly record struct LoudnessValue(double? Value, string? Reason)
{
    internal static LoudnessValue Measured(double value) => new(value, null);
    internal static LoudnessValue Missing(string reason) => new(null, reason);
}
