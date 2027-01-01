namespace WaveLab.Mcp.Bridge.Tests.Dispatch;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialDispatchCollection
{
    public const string Name = "Time-sensitive dispatch";
}