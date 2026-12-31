namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>Last known state. Reading it never calls the platform and never waits for the queue.</summary>
public interface IStatusSource
{
    SessionStatus Read();
}
