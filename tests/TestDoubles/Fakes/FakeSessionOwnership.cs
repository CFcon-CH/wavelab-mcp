using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.TestDoubles.Fakes;

/// <summary>Ownership without a system mutex. Instances sharing one slot behave like bridges in one login session.</summary>
public sealed class FakeSessionOwnership(SemaphoreSlim slot) : ISessionOwnership
{
    public bool IsHeld { get; private set; }

    public ErrorCode? Acquire()
    {
        if (!IsHeld && !slot.Wait(0))
            return ErrorCode.SessionInUse;
        IsHeld = true;
        return null;
    }

    public void Dispose()
    {
        if (IsHeld)
            slot.Release();
        IsHeld = false;
    }
}
