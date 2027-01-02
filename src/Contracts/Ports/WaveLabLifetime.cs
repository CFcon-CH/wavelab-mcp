namespace WaveLab.Mcp.Contracts.Ports;

public enum WaveLabProcessState { Unknown, Visible, Hidden, Exited }

public interface IWaveLabProcess : IDisposable
{
    WaveLabProcessState Read();
}

public sealed record VerifiedWaveLab(Version Version, IWaveLabProcess Process);

public interface IWaveLabHost : IPlatformAccess, IDisposable
{
    Task Completion { get; }
}
