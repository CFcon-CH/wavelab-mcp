using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class ReadSetupTests : IDisposable, IReadConfirmation
{
    private readonly HostFixture fixture = new();
    private readonly List<string> steps = [];
    private string other = "Adapter";
    private bool answer = true;

    public void Dispose() => fixture.Dispose();

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task LockedOrOutsideWindowsNobodyIsAsked(bool unlocked, bool onWindows)
    {
        var host = Start(unlocked, onWindows);

        Assert.False(host.Read().OffersReading);
        Assert.Equal(SetupOutcome.NotAcquired, (await host.AllowReadingAsync(this)).Outcome);

        Assert.Empty(steps);
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
        await host.StopAsync();
    }

    [Fact]
    public async Task ConfirmationCountsOnlyBetweenTwoChecksAndAfterARestart()
    {
        var host = Start();
        Assert.True(host.Read().OffersReading);

        Assert.Equal(SetupOutcome.Completed, (await host.AllowReadingAsync(this)).Outcome);

        Assert.Equal(["check", "ask", "check"], steps);
        Assert.Equal(ErrorCode.InstallationUnproven, host.Read().BlockReason);
        await host.StopAsync();
        var next = Start();
        Assert.Equal((null, false), (next.Read().BlockReason, next.Read().OffersReading));
        Assert.Equal(SetupOutcome.NotAcquired, (await next.AllowReadingAsync(this)).Outcome);
        await next.StopAsync();
    }

    [Fact]
    public async Task RefusalAndOccupiedSurroundingsChangeNothing()
    {
        var host = Start();
        answer = false;
        Assert.Equal(SetupOutcome.Declined, (await host.AllowReadingAsync(this)).Outcome);
        other = "WaveLab13";
        Assert.Equal(new ReadSetup(SetupOutcome.SurroundingsNotClear, SurroundingsFinding.WaveLab), await host.AllowReadingAsync(this));

        Assert.Equal(["check", "ask", "check"], steps);
        Assert.True(host.Read().OffersReading);
        await host.StopAsync();
    }

    public Task<bool> AskAsync()
    {
        steps.Add("ask");
        return Task.FromResult(answer);
    }

    private Dictionary<int, string> ReadProcesses()
    {
        steps.Add("check");
        return new Dictionary<int, string> { [Environment.ProcessId] = "test", [-1] = other };
    }

    private BridgeHost Start(bool unlocked = true, bool onWindows = true) =>
        new(fixture.Parts() with { ReadingUnlocked = unlocked, OnWindows = onWindows, ReadProcesses = ReadProcesses });
}
