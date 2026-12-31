using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Filled before the bridge starts and only read afterwards. B2 registers nothing.</summary>
public sealed class CapabilityRegistry : ICapabilityRegistry
{
    private readonly Dictionary<string, ICapability> entries = new(StringComparer.Ordinal);

    public IReadOnlyCollection<ICapability> All => entries.Values;

    public void Register(ICapability capability) => entries.Add(capability.Name, capability);

    public ICapability? Find(string name) => entries.GetValueOrDefault(name);
}
