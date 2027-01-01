using WaveLab.Mcp.Bridge.Composition;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class SurroundingsCheckTests
{
    [Theory]
    [InlineData(SurroundingsFinding.Clear)]
    [InlineData(SurroundingsFinding.Clear, "Adapter", "explorer")]
    [InlineData(SurroundingsFinding.WaveLab, "WaveLab13")]
    [InlineData(SurroundingsFinding.WaveLab, "wavelab pro")]
    [InlineData(SurroundingsFinding.OtherBridge, "WaveLabMcpBridge")]
    [InlineData(SurroundingsFinding.WaveLabAndBridge, "WaveLab13", "WaveLabMcpBridge", "Adapter")]
    public async Task NamesWhatElseRuns(SurroundingsFinding expected, params string[] others)
    {
        var processes = others.Select((name, index) => (Id: -1 - index, Name: name)).ToDictionary(other => other.Id, other => other.Name);
        processes.Add(Environment.ProcessId, SurroundingsCheck.BridgeProcess);
        var check = new SurroundingsCheck(() => processes);

        Assert.Equal(expected == SurroundingsFinding.Clear, await check.AreClearAsync());

        Assert.Equal(expected, check.Finding);
    }

    [Fact]
    public async Task IncompleteOrFailedListNamesNobody()
    {
        var incomplete = new SurroundingsCheck(() => new Dictionary<int, string> { [-1] = "WaveLab13" });
        var failed = new SurroundingsCheck(() => throw new InvalidOperationException());

        Assert.False(await incomplete.AreClearAsync());
        Assert.False(await failed.AreClearAsync());

        Assert.Equal((SurroundingsFinding.Unclear, SurroundingsFinding.Unclear), (incomplete.Finding, failed.Finding));
    }

    [Fact]
    public async Task RealProcessListContainsThisProcess()
    {
        // No WaveLab and no bridge runs on a test computer.
        Assert.True(await new SurroundingsCheck(SurroundingsCheck.ReadProcesses).AreClearAsync());
    }
}
