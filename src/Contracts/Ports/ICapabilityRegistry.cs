using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>One fixed, reviewed function. It validates its own arguments.</summary>
public interface ICapability
{
    string Name { get; }

    EffectClass Effect { get; }

    /// <summary>Why the capability is blocked, or null.</summary>
    ErrorCode? Block { get; }

    Task<OrderAnswer> ExecuteAsync(Order order);
}

/// <summary>Filled while the bridge is composed. Clients cannot register anything.</summary>
public interface ICapabilityRegistry
{
    IReadOnlyCollection<ICapability> All { get; }

    /// <summary>A name can be registered only once.</summary>
    void Register(ICapability capability);

    ICapability? Find(string name);
}
