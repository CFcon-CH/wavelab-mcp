using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Setup;

/// <summary>Confirmation and surroundings come from test doubles. The product cannot give this permission before B2.</summary>
public sealed class ReadPermissionTests : IDisposable
{
    private readonly TempFolders temp = new();

    public void Dispose() => temp.Dispose();

    private static Answers Surroundings(params bool[] clear)
    {
        var answers = new Answers();
        answers.Surroundings.Clear();
        foreach (bool answer in clear)
            answers.Surroundings.Enqueue(answer);
        return answers;
    }

    private async Task AssertStillBlockedAsync()
    {
        using var bridge = new BridgeRun(temp.Folders);
        await bridge.AssertNothingRunsAsync(ErrorCode.InstallationUnproven);
    }

    [Fact]
    public async Task ItAllowsReadingAndNeverAChange()
    {
        Assert.Equal(SetupOutcome.Completed, await temp.RunSetupAsync(SetupBasis.ReadOnly));

        foreach (var reading in new[] { EffectClass.None, EffectClass.HelperDocument })
        {
            using var bridge = new BridgeRun(temp.Folders);
            var before = await FilesAsync(bridge);
            foreach (var change in new[] { EffectClass.Montage, EffectClass.File, (EffectClass)99 })
                Assert.Equal(ErrorCode.InstallationUnproven, bridge.Dispatch(bridge.NewEntry(change)));

            // Only the single attempt was refused: no intent, no block, no call. Reading goes on.
            Assert.Equal((0, 0), (bridge.Dispatches, bridge.Calls.Calls));
            Assert.Equal(before, await FilesAsync(bridge));
            Assert.Null(bridge.Journal.FindBlock());
            Assert.Null(bridge.Dispatch(bridge.NewEntry(reading)));
            Assert.Null(bridge.Check());
            Assert.Null(bridge.Close());
        }
    }

    /// <summary>The journal itself is open exclusively, so its length and the publications have to do.</summary>
    private Task<(long, int)> FilesAsync(BridgeRun bridge)
    {
        Assert.Empty(bridge.Journal.ReadOpen());
        return Task.FromResult((new FileInfo(temp.Folders.JournalFile).Length, Directory.GetFiles(temp.Folders.Published).Length));
    }

    [Fact]
    public async Task AnUnknownOutcomeBlocksReadingAsWell()
    {
        Assert.Equal(SetupOutcome.Completed, await temp.RunSetupAsync(SetupBasis.ReadOnly));
        using (var bridge = new BridgeRun(temp.Folders))
            Assert.Null(bridge.Dispatch());

        using var next = new BridgeRun(temp.Folders);
        await next.AssertNothingRunsAsync(ErrorCode.PredecessorUnresolved);
    }

    [Fact]
    public async Task WithoutConfirmationNothingIsCreated()
    {
        Assert.Equal(SetupOutcome.Declined, await temp.RunSetupAsync(SetupBasis.ReadOnly, answers: new Answers { Confirmed = false }));

        Assert.Empty(temp.Snapshot());
        await AssertStillBlockedAsync();
    }

    [Theory]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 1)]
    public async Task AnotherBridgeOrWaveLabBeforeOrAfterTheQuestionEndsIt(bool before, bool after, int questions)
    {
        var answers = Surroundings(before, after);

        Assert.Equal(SetupOutcome.SurroundingsNotClear, await temp.RunSetupAsync(SetupBasis.ReadOnly, answers: answers));

        Assert.Equal(questions, answers.Questions);
        Assert.Empty(temp.Snapshot());
        await AssertStillBlockedAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARemainderThatAppearsDuringTheQuestionEndsIt(bool inProofFolder)
    {
        string file = Path.Combine(inProofFolder ? temp.Folders.Setup : temp.Folders.Journal, "rest");
        var answers = new Answers { Asking = () => File.WriteAllText(file, "") };

        Assert.Equal(SetupOutcome.NotEmpty, await temp.RunSetupAsync(SetupBasis.ReadOnly, answers: answers));

        Assert.Single(temp.Snapshot());
        await AssertStillBlockedAsync();
    }

    [Fact]
    public async Task AFolderThatCannotBeReadIsNotEmpty()
    {
        var answers = new Answers { Asking = () => Directory.Delete(temp.Folders.Journal, recursive: true) };

        // On Windows the empty folder can be removed, on macOS it holds the ownership. In both cases nothing is set up.
        Assert.Equal(SetupOutcome.NotEmpty, await temp.RunSetupAsync(SetupBasis.ReadOnly, answers: answers));
        await AssertStillBlockedAsync();
    }

    [Fact]
    public async Task ALaterProofDoesNotTurnItIntoAWritePermission()
    {
        Assert.Equal(SetupOutcome.Completed, await temp.RunSetupAsync(SetupBasis.ReadOnly));
        var before = temp.Snapshot();

        Assert.Equal(SetupOutcome.NotEmpty, await temp.RunSetupAsync());

        Assert.Equal(before, temp.Snapshot());
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Equal(ErrorCode.InstallationUnproven, bridge.Dispatch(bridge.NewEntry(EffectClass.Montage)));
    }
}
