using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Tests.Ownership;

public sealed class SessionFoldersTests
{
    [Fact]
    public void JournalAndProofLieInSeparateFoldersOfTheTargetVersion()
    {
        var folders = new SessionFolders("root", "13");

        Assert.Equal(Path.Combine("root", "CFcon", "WaveLabMcp", "13", "journal.jsonl"), folders.JournalFile);
        Assert.Equal(Path.Combine("root", "CFcon", "WaveLabMcpSetup", "13", "installation.json"), folders.ProofFile);
        Assert.Equal(Path.Combine("root", "CFcon", "WaveLabMcpSetup", "13", "setup.lock"), folders.SetupLock);
        Assert.Equal(Path.Combine(folders.Journal, "published", "p-00000000000000000042.json"), folders.PublicationFile(42));
    }

    [Fact]
    public void TheCurrentUserHasOneAbsoluteFolderForVersion13()
    {
        var folders = SessionFolders.ForCurrentUser();

        Assert.True(Path.IsPathFullyQualified(folders.Journal));
        Assert.Equal("13", Path.GetFileName(folders.Journal));
        if (OperatingSystem.IsMacOS())
            Assert.Contains("/Library/Application Support/CFcon/", folders.Journal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "13")]
    [InlineData("root", "")]
    public void WithoutRootOrVersionThereIsNoFolder(string root, string version) =>
        Assert.Throws<ArgumentException>(() => new SessionFolders(root, version));

    [Fact]
    public void ALinkedOrUntrustedFolderIsRefused()
    {
        using var temp = new TempFolders();
        string real = Path.Combine(temp.Root, "real");
        string link = Path.Combine(temp.Root, "link");
        var platform = new FaultyPlatform { Trust = _ => true };
        platform.CreateFolder(real);

        Assert.True(SessionFolders.IsTrusted(platform, real));
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, real);
            Assert.False(SessionFolders.IsTrusted(platform, link));
        }

        platform.Trust = _ => false;
        Assert.False(SessionFolders.IsTrusted(platform, real));
    }
}
