using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

/// <summary>The course of the second test with WaveLab, replayed with the parts of the product and without WaveLab.</summary>
public sealed class SecondTestReplayTests
{
    [Fact]
    public async Task AFailedStartIsReleasedAfterWaveLabAndTheBridgeHaveEnded()
    {
        var processes = new ProcessList();
        var failed = new LifetimeHost { BeforeActivationReturn = processes.ShowConflict };
        await using var test = await LifetimeFixture.StartAsync([failed, new()], readProcesses: processes.Read);
        test.Host.ProcessesAbsent = true;
        test.Host.UsedNumbers.Add(4711);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));

        // The user closes WaveLab. The bridge notices it without any proof.
        processes.Show();
        Assert.Equal(WaveLabOpening.Unknown, test.Bridge.Read().WaveLabOpening);
        test.Host.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(WaveLabOpening.RestartRequired, test.Bridge.Read().WaveLabOpening);
        await HostFixture.UntilAsync(() => failed.Disposals == 1);
        // The same bridge cannot release its own order and starts nothing more.
        Assert.NotEqual(BlockCheck.Released, await CheckAsync(test));
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, test.Factories);
        Assert.Equal(WaveLabQuit.Allowed, test.Bridge.RequestQuit(false));

        test.Host.UsedNumbers.Clear();
        await test.RestartAsync(processes.Read);
        Assert.Equal(SessionState.ReconciliationRequired, test.Bridge.Read().Status.State);
        Assert.Equal(BlockCheck.Released, await CheckAsync(test));

        var released = test.Bridge.Read();
        Assert.Equal((BlockScope.None, 0, WaveLabOpening.CanOpen), (released.Status.Block, released.Open.Count, released.WaveLabOpening));
        Assert.Equal(1, test.Factories);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(2, test.Factories);
    }

    /// <summary>The check waits on the clock of the bridge, so the clock runs until it answers.</summary>
    private static async Task<BlockCheck> CheckAsync(LifetimeFixture test)
    {
        var check = Task.Run(test.Bridge.CheckBlockAsync);
        await HostFixture.UntilAsync(() =>
        {
            test.Host.Clock.Advance(TimeSpan.FromSeconds(1));
            return check.IsCompleted;
        });
        return await check;
    }
}

/// <summary>Stands in for the process list of the computer. It always contains the process that reads it.</summary>
internal sealed class ProcessList
{
    private IReadOnlyDictionary<int, string>? processes;

    public ProcessList() => Show();

    public void Show(params string[] others)
    {
        var shown = others.Select((name, index) => (Id: Environment.ProcessId + 1 + index, Name: name))
            .ToDictionary(other => other.Id, other => other.Name);
        shown.Add(Environment.ProcessId, SurroundingsCheck.BridgeProcess);
        Volatile.Write(ref processes, shown);
    }

    /// <summary>Two versions at once end a start with verification_failed, without a proof and without waiting.</summary>
    public void ShowConflict() => Show("WaveLab13", "WaveLab12");

    public void Fail() => Volatile.Write(ref processes, null);

    public IReadOnlyDictionary<int, string> Read() => Volatile.Read(ref processes) ?? throw new InvalidOperationException();
}
