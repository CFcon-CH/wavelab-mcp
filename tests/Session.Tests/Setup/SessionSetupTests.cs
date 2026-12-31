using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Setup;

public sealed class SessionSetupTests : IDisposable
{
    private readonly TempFolders temp = new();

    public void Dispose() => temp.Dispose();

    /// <summary>The proof comes from a test double. It is no qualified proof of a first installation.</summary>
    [Fact]
    public async Task AProvenFirstInstallationCreatesProofAndJournal()
    {
        Assert.Equal(SetupOutcome.Completed, await temp.RunSetupAsync());

        string line = await File.ReadAllTextAsync(temp.Folders.ProofFile);
        Assert.Equal(line, await File.ReadAllTextAsync(temp.Folders.JournalFile));
        Assert.Contains($"\"target\":\"{temp.Version}\",\"basis\":\"proven\",\"generation\":1}}", line, StringComparison.Ordinal);
        Assert.Equal(2, temp.Snapshot().Count);
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch(bridge.NewEntry(EffectClass.File)));
    }

    [Fact]
    public async Task WithoutAProofNothingIsCreated()
    {
        Assert.Equal(SetupOutcome.NotProven, await temp.RunSetupAsync(answers: new Answers { FirstInstallation = false }));

        Assert.Empty(temp.Snapshot());
        using var bridge = new BridgeRun(temp.Folders);
        await bridge.AssertNothingRunsAsync(ErrorCode.InstallationUnproven);
        Assert.Equal(0, bridge.Journal.Generation);
    }

    [Fact]
    public async Task TheBridgeNeverCreatesAJournal()
    {
        using (var bridge = new BridgeRun(temp.Folders))
            await bridge.AssertNothingRunsAsync(ErrorCode.InstallationUnproven);

        if (Directory.Exists(temp.Root))
            Assert.Empty(temp.Snapshot());
    }

    /// <summary>Repeated setup, update and repair are the same call.</summary>
    [Theory]
    [InlineData(true, true, ErrorCode.PredecessorUnresolved)]
    [InlineData(true, false, ErrorCode.JournalMissing)]
    [InlineData(false, true, ErrorCode.InstallationUnproven)]
    public async Task AFurtherSetupChangesNothingAndLiftsNoBlock(bool proof, bool journal, ErrorCode block)
    {
        Assert.Equal(SetupOutcome.Completed, await temp.RunSetupAsync());
        using (var bridge = new BridgeRun(temp.Folders))
            Assert.Null(bridge.Dispatch());
        if (!proof)
            File.Delete(temp.Folders.ProofFile);
        if (!journal)
            File.Delete(temp.Folders.JournalFile);
        var before = temp.Snapshot();
        var answers = new Answers();

        Assert.Equal(SetupOutcome.NotEmpty, await temp.RunSetupAsync(answers: answers));
        Assert.Equal(SetupOutcome.NotEmpty, await temp.RunSetupAsync(SetupBasis.ReadOnly, answers: answers));

        Assert.Equal(0, answers.Questions);
        Assert.Equal(before, temp.Snapshot());
        using var next = new BridgeRun(temp.Folders);
        await next.AssertNothingRunsAsync(block);
    }

    [Theory]
    [InlineData("setup-x.tmp", true)]
    [InlineData("anything", true)]
    [InlineData("setup-x.tmp", false)]
    [InlineData("published", false)]
    public async Task AnyRemainderEndsTheSetup(string name, bool inProofFolder)
    {
        string folder = inProofFolder ? temp.Folders.Setup : temp.Folders.Journal;
        FaultyPlatform.Real.CreateFolder(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, name), "");

        Assert.Equal(SetupOutcome.NotEmpty, await temp.RunSetupAsync());
        Assert.Single(temp.Snapshot());
    }

    [Fact]
    public async Task WithoutOwnershipThereIsNoSetup()
    {
        using var ownership = new SessionOwnership(FaultyPlatform.Real, temp.Folders);
        var setup = new SessionSetup(ownership, temp.Folders, FaultyPlatform.Real, TimeProvider.System);

        Assert.Equal(SetupOutcome.NotAcquired, await setup.InstallAsync(new Answers()));
        Assert.False(Directory.Exists(temp.Folders.Setup));
    }

    [Fact]
    public async Task AnUntrustedFolderEndsTheSetup()
    {
        Assert.Equal(SetupOutcome.NotAcquired, await temp.RunSetupAsync(platform: new FaultyPlatform { Trust = _ => false }));
        Assert.Equal(SetupOutcome.NotAcquired, await temp.RunSetupAsync(platform: new FaultyPlatform
        {
            Trust = folder => folder == temp.Folders.Setup,
        }));
        Assert.Empty(temp.Snapshot());
    }

    /// <summary>Two login sessions have their own ownership but share the files of the user.</summary>
    [Fact]
    public async Task OnlyOneOfTwoSessionsSetsUp()
    {
        using var slot = new SemaphoreSlim(1);
        using var otherSession = new TestDoubles.Fakes.FakeSessionOwnership(slot);
        Assert.Null(otherSession.Acquire());
        var second = new SessionSetup(otherSession, temp.Folders, new FaultyPlatform(), TimeProvider.System);
        var refused = new Answers();
        SetupOutcome? inner = null;
        var answers = new Answers { Asking = () => inner = second.InstallAsync(refused).GetAwaiter().GetResult() };

        Assert.Equal(SetupOutcome.Completed, await temp.RunSetupAsync(answers: answers));

        Assert.Equal(SetupOutcome.NotAcquired, inner);
        Assert.Equal(0, refused.Questions);
        var before = temp.Snapshot();
        Assert.Equal(SetupOutcome.NotEmpty, await second.InstallAsync(refused));
        Assert.Equal(before, temp.Snapshot());
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Journal.FindBlock());
    }
}
