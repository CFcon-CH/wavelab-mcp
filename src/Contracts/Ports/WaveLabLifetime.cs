namespace WaveLab.Mcp.Contracts.Ports;

// Unknown lacks a process-lifetime proof; WindowUnknown says only that the window observation failed.
public enum WaveLabProcessState { Unknown, Visible, Hidden, Exited, WindowUnknown }

public interface IWaveLabProcess : IDisposable
{
    WaveLabProcessState Read();
}

public sealed record VerifiedWaveLab(Version Version, IWaveLabProcess Process);

public interface IWaveLabHost : IPlatformAccess, IDisposable
{
    Task Completion { get; }
}
