namespace WaveLab.Mcp.Windows.ComHost;

/// <summary>A caller-supplied COM binding. The host opens, uses and disposes it on its STA.</summary>
public interface IComSession : IDisposable
{
    bool CheckReady();
}
