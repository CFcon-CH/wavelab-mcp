using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Dispatch;

/// <summary>Rechecks an existing permission at handoff. It never prompts or grants permission.</summary>
public interface IDispatchPermission
{
    ErrorCode? Check(Order order);
}
