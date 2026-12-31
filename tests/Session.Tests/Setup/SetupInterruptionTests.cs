using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Setup;

/// <summary>An incomplete setup is neither continued nor overwritten.</summary>
public sealed class SetupInterruptionTests : IDisposable
{
    private readonly TempFolders temp = new();

    public void Dispose() => temp.Dispose();

    [Theory]
    [InlineData("open setup.lock", ErrorCode.InstallationUnproven, true)]
    [InlineData("open setup of WaveLabMcpSetup", ErrorCode.InstallationUnproven, true)]
    [InlineData("torn setup of WaveLabMcpSetup", ErrorCode.InstallationUnproven, false)]
    [InlineData("synced setup of WaveLabMcpSetup", ErrorCode.InstallationUnproven, false)]
    [InlineData("synced setup of WaveLabMcp", ErrorCode.InstallationUnproven, false)]
    [InlineData("create published", ErrorCode.InstallationUnproven, false)]
    [InlineData("renaming installation.json", ErrorCode.InstallationUnproven, false)]
    [InlineData("renamed installation.json", ErrorCode.JournalMissing, false)]
    [InlineData("renaming journal.jsonl", ErrorCode.JournalMissing, false)]
    [InlineData("renamed journal.jsonl", null, false)]
    public async Task ASetupAbortedAtAnyBoundaryStaysAsItIs(string step, ErrorCode? block, bool canStartAgain)
    {
        using (var child = new ChildProcess(["setup", temp.Root, temp.Version, step]))
        {
            await child.WaitAsync();
            Assert.True(child.WasKilled, $"The step was not reached: {step}");
        }
        using (var bridge = new BridgeRun(temp.Folders))
            Assert.Equal(block, bridge.Journal.FindBlock());
        var before = temp.Snapshot();

        var again = await temp.RunSetupAsync();

        Assert.Equal(canStartAgain ? SetupOutcome.Completed : SetupOutcome.NotEmpty, again);
        if (!canStartAgain)
            Assert.Equal(before, temp.Snapshot());
    }

    [Theory]
    [InlineData("written setup of WaveLabMcpSetup")]
    [InlineData("written setup of WaveLabMcp")]
    [InlineData("create published")]
    public async Task AFailureBeforeTheFirstRenameIsIncomplete(string step)
    {
        var platform = new FaultyPlatform { Step = reached => ThrowAt(step, reached) };

        Assert.Equal(SetupOutcome.Incomplete, await temp.RunSetupAsync(platform: platform));

        using var bridge = new BridgeRun(temp.Folders);
        Assert.Equal(ErrorCode.InstallationUnproven, bridge.Journal.FindBlock());
    }

    [Fact]
    public async Task AFailedLockEndsTheSetup()
    {
        var platform = new FaultyPlatform { Step = reached => ThrowAt("open setup.lock", reached) };

        Assert.Equal(SetupOutcome.NotAcquired, await temp.RunSetupAsync(platform: platform));
    }

    /// <summary>After any reported failure nothing more is written, even if the proof is there.</summary>
    [Theory]
    [InlineData("installation.json", false, true, SetupOutcome.Incomplete, ErrorCode.InstallationUnproven)]
    [InlineData("installation.json", true, true, SetupOutcome.Incomplete, ErrorCode.JournalMissing)]
    [InlineData("journal.jsonl", false, true, SetupOutcome.Incomplete, ErrorCode.JournalMissing)]
    [InlineData("journal.jsonl", true, true, SetupOutcome.Completed, null)]
    [InlineData("journal.jsonl", true, false, SetupOutcome.Unknown, null)]
    [InlineData("journal.jsonl", false, false, SetupOutcome.Unknown, ErrorCode.JournalMissing)]
    public async Task AFailedRenameIsReportedAsWhatTheFilesProve(string file, bool renamed, bool provable, SetupOutcome outcome, ErrorCode? block)
    {
        var platform = new FaultyPlatform();
        platform.Renaming = (source, target) =>
        {
            if (Path.GetFileName(target) != file)
                return FaultyPlatform.Real.Rename(source, target);
            if (renamed)
                FaultyPlatform.Real.Rename(source, target);
            if (!provable)
                platform.Absence = _ => false;
            return RenameOutcome.Failed;
        };

        Assert.Equal(outcome, await temp.RunSetupAsync(platform: platform));

        using var bridge = new BridgeRun(temp.Folders);
        Assert.Equal(block, bridge.Journal.FindBlock());
    }

    private static void ThrowAt(string step, string reached)
    {
        if (reached == step)
            throw new IOException(step);
    }
}
