using WaveLab.Mcp.Contracts.BuildInfo;

namespace WaveLab.Mcp.Contracts.Tests.BuildInfo;

public sealed class RunningMarkTests
{
    private readonly string name = $"wavelab-p1-{Guid.NewGuid():N}";

    /// <summary>Setup looks for the mark by its name. Bridge and adapters hold it at the same time.</summary>
    [Fact]
    public void SetupSeesTheMarkUntilTheLastProgramHasEnded()
    {
        var first = RunningMark.Hold(name);
        var second = RunningMark.Hold(name);
        Assert.Equal(OperatingSystem.IsWindows(), IsSeen());

        first?.Dispose();
        Assert.Equal(OperatingSystem.IsWindows(), IsSeen());
        second?.Dispose();
        Assert.False(IsSeen());
    }

    [Fact]
    public void TheProgramWorksWithoutTheMark()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(RunningMark.Hold());
            return;
        }
        // The name belongs to another kind of object.
        using var other = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        Assert.Null(RunningMark.Hold(name));
    }

    private bool IsSeen()
    {
        if (!OperatingSystem.IsWindows() || !Mutex.TryOpenExisting(name, out var found))
            return false;
        found.Dispose();
        return true;
    }
}
