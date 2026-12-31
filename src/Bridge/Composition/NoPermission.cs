using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Refuses every handoff. The first capability brings its own permission.</summary>
public sealed class NoPermission : IDispatchPermission
{
    public ErrorCode? Check(Order order) => ErrorCode.NotDispatched;
}
