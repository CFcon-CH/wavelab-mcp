using System.Diagnostics;
using System.Globalization;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Ownership;

public sealed class SessionOwnershipTests : IDisposable
{
    private readonly TempFolders temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void OnlyOneBridgeOwnsTheSessionUntilItEnds()
    {
        using var first = new SessionOwnership(FaultyPlatform.Real, temp.Folders);
        using var second = new SessionOwnership(FaultyPlatform.Real, temp.Folders);

        Assert.Null(first.Acquire());
        Assert.Null(first.Acquire());
        Assert.Equal(ErrorCode.SessionInUse, second.Acquire());
        Assert.True(first.IsHeld);
        Assert.False(second.IsHeld);

        first.Dispose();
        Assert.False(first.IsHeld);
        Assert.Null(second.Acquire());
    }

    [Fact]
    public void OwnershipOfAnotherTargetVersionIsSeparate()
    {
        using var other = new TempFolders();
        using var first = new SessionOwnership(FaultyPlatform.Real, temp.Folders);
        using var second = new SessionOwnership(FaultyPlatform.Real, new SessionFolders(temp.Root, other.Version));

        Assert.Null(first.Acquire());
        Assert.Null(second.Acquire());
    }

    [Fact]
    public void AnyFailureMeansNotAcquired()
    {
        var platform = new FaultyPlatform { Step = _ => throw new UnauthorizedAccessException() };
        using var ownership = new SessionOwnership(platform, temp.Folders);

        Assert.Equal(ErrorCode.SessionInUse, ownership.Acquire());
        Assert.False(ownership.IsHeld);
    }

    [Fact]
    public async Task WithoutOwnershipTheJournalIsNotEvenOpened()
    {
        using var ready = await TempFolders.SetUpAsync();
        using var first = new BridgeRun(ready.Folders);
        using var second = new BridgeRun(ready.Folders);

        Assert.Equal(ErrorCode.SessionInUse, second.Acquired);
        Assert.Equal(0, second.Platform.Opened);
        await second.AssertNothingRunsAsync(ErrorCode.SessionInUse);
        Assert.Null(first.Dispatch());
    }

    [Fact]
    public async Task OfTwoRealProcessesExactlyOneOwnsTheSession()
    {
        string[] role = ["own", temp.Root, temp.Version];
        using var first = new ChildProcess(role);
        using var second = new ChildProcess(role);

        string?[] answers = [await first.ReadLineAsync(), await second.ReadLineAsync()];

        Assert.Equal([ChildRoles.Held, ChildRoles.Refused], answers.Order(StringComparer.Ordinal));
        await first.FinishAsync();
        await second.FinishAsync();
    }

    [Fact]
    public async Task ACrashEndsTheOwnershipWithoutADelay()
    {
        using var child = new ChildProcess(["own", temp.Root, temp.Version]);
        using var ownership = new SessionOwnership(FaultyPlatform.Real, temp.Folders);
        Assert.Equal(ChildRoles.Held, await child.ReadLineAsync());
        Assert.Equal(ErrorCode.SessionInUse, ownership.Acquire());

        await child.KillAsync();

        Assert.Null(ownership.Acquire());
    }

    [Fact]
    public async Task AProcessStartedByTheBridgeDoesNotInheritTheOwnership()
    {
        using var bridge = new ChildProcess(["own-with-child", temp.Root, temp.Version]);
        string id = Assert.IsType<string>(await bridge.ReadLineAsync());
        using var survivor = Process.GetProcessById(int.Parse(id, CultureInfo.InvariantCulture));
        using var ownership = new SessionOwnership(FaultyPlatform.Real, temp.Folders);
        Assert.Equal(ErrorCode.SessionInUse, ownership.Acquire());

        await bridge.KillAsync();
        var acquired = ownership.Acquire();
        bool survived = !survivor.HasExited;
        survivor.Kill();

        Assert.True(survived);

        Assert.Null(acquired);
    }

    [Fact]
    public void OnlyWindowsAndMacOSAreSupported()
    {
        if (OperatingSystem.IsLinux())
            Assert.Throws<PlatformNotSupportedException>(HostPlatforms.Detect);
        else
            Assert.NotNull(HostPlatforms.Detect());
    }

    [Fact]
    public void TheBridgeKnowsItsOwnProcess()
    {
        var process = HostPlatforms.CurrentProcess();

        Assert.Equal(Environment.ProcessId, process.Id);
        Assert.InRange(process.StartedAt, DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now);
    }
}
