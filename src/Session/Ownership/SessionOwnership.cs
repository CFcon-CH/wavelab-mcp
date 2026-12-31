using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Session.Ownership;

/// <summary>Held until it is disposed or the process ends. After a crash the system releases it, there is no expiry.</summary>
public sealed class SessionOwnership(IHostPlatform platform, SessionFolders folders) : ISessionOwnership
{
    private IDisposable? held;

    public bool IsHeld => held is not null;

    public ErrorCode? Acquire()
    {
        if (IsHeld)
            return null;
        try
        {
            held = platform.TryOwn(folders);
        }
        catch (Exception)
        {
            // Whatever went wrong, ownership is not proven.
            return ErrorCode.SessionInUse;
        }
        return IsHeld ? null : ErrorCode.SessionInUse;
    }

    public void Dispose()
    {
        held?.Dispose();
        held = null;
    }
}
