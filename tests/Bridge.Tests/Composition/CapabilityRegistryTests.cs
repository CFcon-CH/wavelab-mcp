using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class CapabilityRegistryTests
{
    [Fact]
    public void ExactNameIsFoundAndCannotBeRegisteredTwice()
    {
        var registry = new CapabilityRegistry();
        var capability = new Named("read");
        registry.Register(capability);

        Assert.Same(capability, registry.Find("read"));
        Assert.Null(registry.Find("Read"));
        Assert.Same(capability, Assert.Single(registry.All));
        Assert.Throws<ArgumentException>(() => registry.Register(new Named("read")));
    }

    private sealed class Named(string name) : ICapability
    {
        public string Name => name;

        public EffectClass Effect => EffectClass.None;

        public ErrorCode? Block => null;

        public Task<OrderAnswer> ExecuteAsync(Order order) => throw new NotSupportedException();
    }
}
