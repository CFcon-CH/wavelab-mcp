using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>
/// Exclusive ownership per user, login session and WaveLab target version. It has no expiry, is not handed over
/// and ends when the bridge disposes it.
/// </summary>
public interface ISessionOwnership : IDisposable
{
    bool IsHeld { get; }

    /// <summary>Atomic. Null on success. Must succeed before the bridge binds its port.</summary>
    ErrorCode? Acquire();
}
