using System.Text.Json;
using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Loudness.Wav;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Bridge.Loudness.Service;

/// <summary>Turns what the meter reports into the closed values of the contract.</summary>
internal static class MeasurementResults
{
    /// <summary>Change the number with every change of the meter that can change a value.</summary>
    internal const string Method = "ITU-R BS.1770-5, loudness range after EBU Tech 3342, meter 1";

    public static LoudnessMeasurement Describe(LoudnessResult result) => new(Read(result.Integrated), Read(result.MaxShortTerm),
        Read(result.MaxMomentary), Read(result.Range), Read(result.TruePeak), result.Source.Duration, result.Source.SampleRate,
        result.Source.Channels, result.Source.SampleFormat, Method);

    public static MeasurementFailure Describe(WaveFailure failure) =>
        new(Named<ErrorCode>(failure.Code), failure.Reason is { } reason ? Named<ErrorReason>(reason) : null);

    private static LoudnessReading Read(LoudnessValue value) =>
        new(value.Value, value.Reason is { } reason ? Named<MissingReason>(reason) : null);

    private static T Named<T>(string name) where T : struct, Enum =>
        Enum.GetValues<T>().Single(value => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()) == name);
}
