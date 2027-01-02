using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComHost;

public sealed class ProcessWindowsTests
{
    [Theory]
    [InlineData(true, WaveLabProcessState.Exited)]
    [InlineData(false, WaveLabProcessState.Unknown)]
    public void AWindowObservationCannotOverrideAnExitOrUncertainWait(bool exited, WaveLabProcessState expected)
    {
        var observations = new Queue<ProcessWait>([ProcessWait.Running, exited ? ProcessWait.Exited : ProcessWait.Unknown]);
        Assert.Equal(expected, WindowsWaveLabProcess.ReadState(observations.Dequeue, () => WaveLabProcessState.Visible));
        Assert.Empty(observations);
    }

    [Theory]
    [InlineData(0, WaveLabProcessState.WindowUnknown)] // Target session unavailable
    [InlineData(1, WaveLabProcessState.WindowUnknown)] // Observer session unavailable
    [InlineData(2, WaveLabProcessState.WindowUnknown)] // Different session
    [InlineData(3, WaveLabProcessState.WindowUnknown)] // Census unsuccessful
    [InlineData(4, WaveLabProcessState.Hidden)]  // Window disappeared
    [InlineData(5, WaveLabProcessState.Hidden)]  // Window belongs to another process
    [InlineData(6, WaveLabProcessState.Hidden)]  // Window is not visible
    [InlineData(7, WaveLabProcessState.Visible)]
    public void OnlyAVisibleWindowOwnedByTheProvenProcessCounts(int scenario, WaveLabProcessState expected)
    {
        const uint target = 80;
        const uint observer = 20;
        int Session(uint pid, out uint session)
        {
            session = pid == observer && scenario == 2 ? 2u : 1u;
            return (pid == target && scenario == 0 || pid == observer && scenario == 1) ? 0 : 1;
        }
        uint Owner(nint window, out uint pid)
        {
            Assert.Equal((nint)82, window);
            pid = scenario == 5 ? observer : target;
            return scenario == 4 ? 0u : 54u;
        }
        int Enumerate(ProcessWindows.WindowCallback visit, nint state)
        {
            Assert.InRange(scenario, 3, 7);
            return scenario == 3 ? 0 : visit(82, state);
        }
        var windows = new ProcessWindows(Session, Enumerate, Owner, _ => scenario == 6 ? 0 : 1);
        Assert.Equal(expected, windows.Read(target, observer));
    }
}
