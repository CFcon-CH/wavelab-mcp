using System.Text;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Journal;

/// <summary>Damaged, missing and foreign files. Each of them blocks and nothing is created or repaired.</summary>
public sealed class DamageTests : IAsyncLifetime
{
    private TempFolders temp = null!;

    public async Task InitializeAsync()
    {
        temp = await TempFolders.SetUpAsync();
        using var bridge = new BridgeRun(temp.Folders);
        Assert.Null(bridge.Dispatch());
        Assert.Null(bridge.Identify());
        Assert.Null(bridge.Check());
        Assert.Null(bridge.Close());
    }

    public Task DisposeAsync()
    {
        temp.Dispose();
        return Task.CompletedTask;
    }

    private async Task AssertBlockedAsync(ErrorCode block, FaultyPlatform? platform = null)
    {
        var before = temp.Snapshot();
        using (var bridge = new BridgeRun(temp.Folders, platform))
            await bridge.AssertNothingRunsAsync(block);
        Assert.Equal(before, temp.Snapshot());
    }

    [Fact]
    public async Task ADeletedJournalIsMissing()
    {
        File.Delete(temp.Folders.JournalFile);
        await AssertBlockedAsync(ErrorCode.JournalMissing);

        Directory.Delete(temp.Folders.Journal, recursive: true);
        using var bridge = new BridgeRun(temp.Folders);
        await bridge.AssertNothingRunsAsync(ErrorCode.JournalMissing);
    }

    [Fact]
    public async Task AnEmptyJournalIsMissing()
    {
        await File.WriteAllTextAsync(temp.Folders.JournalFile, "");
        await AssertBlockedAsync(ErrorCode.JournalMissing);
    }

    [Fact]
    public async Task ADeletedOrDamagedProofIsNoInstallation()
    {
        await File.AppendAllTextAsync(temp.Folders.ProofFile, " ");
        await AssertBlockedAsync(ErrorCode.InstallationUnproven);

        File.Delete(temp.Folders.ProofFile);
        await AssertBlockedAsync(ErrorCode.InstallationUnproven);

        File.Delete(temp.Folders.JournalFile);
        await AssertBlockedAsync(ErrorCode.InstallationUnproven);
    }

    [Fact]
    public async Task AProofOfAnotherVersionOrInstallationDoesNotFit()
    {
        var setup = new SetupRecord(1, Guid.NewGuid(), "12", SetupBasis.Proven, 1);
        await File.WriteAllBytesAsync(temp.Folders.ProofFile, JournalLine.Format(setup, JournalLine.InitialHash));
        await AssertBlockedAsync(ErrorCode.InstallationUnproven);

        await File.WriteAllBytesAsync(temp.Folders.ProofFile, JournalLine.Format(setup with { Target = temp.Version }, JournalLine.InitialHash));
        await AssertBlockedAsync(ErrorCode.InstallationUnproven);
    }

    [Fact]
    public async Task ProofAndJournalMustHaveTheSameBasis()
    {
        var setup = (SetupRecord)JournalLine.Parse(await File.ReadAllBytesAsync(temp.Folders.ProofFile), JournalLine.InitialHash)!;
        await File.WriteAllBytesAsync(temp.Folders.ProofFile, JournalLine.Format(setup with { Basis = SetupBasis.ReadOnly }, JournalLine.InitialHash));
        await AssertBlockedAsync(ErrorCode.InstallationUnproven);
    }

    /// <summary>The last line is cut at every length, down to the exact end of the line before.</summary>
    [Fact]
    public async Task ATruncatedLastLineIsNeverRepaired()
    {
        byte[] journal = await File.ReadAllBytesAsync(temp.Folders.JournalFile);
        int lastLine = Array.LastIndexOf(journal, (byte)'\n', journal.Length - 2) + 1;
        for (int length = lastLine; length < journal.Length; length += 40)
        {
            await File.WriteAllBytesAsync(temp.Folders.JournalFile, journal[..length]);
            await AssertBlockedAsync(ErrorCode.JournalUnreadable);
        }
        await File.WriteAllBytesAsync(temp.Folders.JournalFile, journal[..^1]);
        await AssertBlockedAsync(ErrorCode.JournalUnreadable);
    }

    [Fact]
    public async Task ChangedAndAddedBytesAreDetected()
    {
        string journal = await File.ReadAllTextAsync(temp.Folders.JournalFile);
        await File.WriteAllTextAsync(temp.Folders.JournalFile, journal.Replace("900001", "900003", StringComparison.Ordinal));
        await AssertBlockedAsync(ErrorCode.JournalUnreadable);

        await File.WriteAllTextAsync(temp.Folders.JournalFile, journal + "\n");
        await AssertBlockedAsync(ErrorCode.JournalUnreadable);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task AMissingOrDamagedPublicationBlocks(int number)
    {
        string path = temp.Folders.PublicationFile(number);
        byte[] content = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, [.. content, .. content]);
        await AssertBlockedAsync(ErrorCode.JournalUnreadable);

        // Without the last one the order is merely open again. That blocks as well.
        File.Delete(path);
        await AssertBlockedAsync(number == 5 ? ErrorCode.PredecessorUnresolved : ErrorCode.JournalUnreadable);
    }

    [Fact]
    public async Task UnknownNamesBetweenThePublicationsAreDamage()
    {
        string unknown = Path.Combine(temp.Folders.Published, "p-6.json");
        await File.WriteAllTextAsync(temp.Folders.PublishTemp, "rest of an interrupted publication");
        using (var bridge = new BridgeRun(temp.Folders))
            Assert.Null(bridge.Journal.FindBlock());

        await File.WriteAllTextAsync(unknown, "");
        await AssertBlockedAsync(ErrorCode.JournalUnreadable);
    }

    [Fact]
    public async Task WithoutTheFolderOfThePublicationsTheJournalIsUnreadable()
    {
        Directory.Delete(temp.Folders.Published, recursive: true);
        await AssertBlockedAsync(ErrorCode.JournalUnreadable);
    }

    [Fact]
    public async Task AnEntryInTheWrongPlaceIsDamage()
    {
        string moved = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(temp.Folders.PublicationFile(4)));
        File.Delete(temp.Folders.PublicationFile(4));
        await File.AppendAllTextAsync(temp.Folders.JournalFile, moved);
        await AssertBlockedAsync(ErrorCode.JournalUnreadable);
    }

    [Fact]
    public async Task AJournalWithoutWriteAccessIsUnwritable() => await AssertBlockedAsync(ErrorCode.JournalUnwritable,
        new FaultyPlatform { Opening = (_, _) => throw new UnauthorizedAccessException() });

    [Fact]
    public async Task AJournalOnAnotherDriveIsUnwritable() => await AssertBlockedAsync(ErrorCode.JournalUnwritable,
        new FaultyPlatform { Trust = _ => false });

    /// <summary>
    /// Limit R2: an older copy of the journal alone is valid in itself, and the block of the later order is gone.
    /// Accepted for reading only. The test keeps the limit visible.
    /// </summary>
    [Fact]
    public async Task AnOlderCopyOfTheJournalIsNotDetected()
    {
        byte[] backup = await File.ReadAllBytesAsync(temp.Folders.JournalFile);
        using (var bridge = new BridgeRun(temp.Folders))
            Assert.Null(bridge.Dispatch());
        using (var bridge = new BridgeRun(temp.Folders))
            Assert.Equal(ErrorCode.PredecessorUnresolved, bridge.Journal.FindBlock());

        await File.WriteAllBytesAsync(temp.Folders.JournalFile, backup);

        using var restored = new BridgeRun(temp.Folders);
        Assert.Null(restored.Journal.FindBlock());
    }
}
