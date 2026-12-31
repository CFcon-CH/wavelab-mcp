namespace WaveLab.Mcp.Bridge.Loudness.Wav;

/// <summary>A WAV input could not be measured. Contains no data from the input.</summary>
public sealed class WaveFailure : Exception
{
    private WaveFailure(string code, string? reason) : base(reason ?? code)
    {
        Code = code;
        Reason = reason;
    }

    public string Code { get; }
    public string? Reason { get; }

    internal static WaveFailure Invalid() => new("file_invalid", null);
    internal static WaveFailure Unsupported(string reason) => new("file_unsupported", reason);
}
