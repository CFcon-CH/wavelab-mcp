using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>
/// The same expectations on every runner. On Windows and macOS they test the product, on Linux only the test platform.
/// </summary>
public sealed class HostPlatformTests : IDisposable
{
    private readonly TempFolders temp = new();
    private readonly IHostPlatform platform = FaultyPlatform.Real;
    private readonly string folder;

    public HostPlatformTests()
    {
        folder = temp.Folders.Journal;
        platform.CreateFolder(folder);
    }

    public void Dispose() => temp.Dispose();

    [Fact]
    public void AnOpenFileKeepsEveryoneElseOut()
    {
        string path = Path.Combine(folder, "file");
        using (platform.Open(path, FileMode.CreateNew))
            Assert.Throws<IOException>(() => platform.Open(path, FileMode.Open));

        platform.Open(path, FileMode.Open).Dispose();
        Assert.Throws<IOException>(() => platform.Open(path, FileMode.CreateNew));
        Assert.Throws<FileNotFoundException>(() => platform.Open(path + "2", FileMode.Open));
    }

    [Fact]
    public void WrittenContentIsSynced()
    {
        string path = Path.Combine(folder, "file");
        using (var file = platform.Open(path, FileMode.CreateNew))
        {
            file.Write("content"u8);
            platform.Flush(file);
        }

        Assert.Equal("content", File.ReadAllText(path));
    }

    [Fact]
    public void ARenameNeverReplacesAFile()
    {
        string source = Path.Combine(folder, "source");
        string target = Path.Combine(folder, "target");
        File.WriteAllText(source, "new");

        Assert.Equal(RenameOutcome.Done, platform.Rename(source, target));
        Assert.True(platform.IsAbsent(source));
        Assert.Equal("new", File.ReadAllText(target));

        File.WriteAllText(source, "newer");
        Assert.Equal(RenameOutcome.Failed, platform.Rename(source, target));
        Assert.Equal("newer", File.ReadAllText(source));
        Assert.Equal("new", File.ReadAllText(target));
    }

    [Fact]
    public void OnlyAMissingNameIsAbsent()
    {
        string path = Path.Combine(folder, "file");

        Assert.True(platform.IsAbsent(path));
        File.WriteAllText(path, "");
        Assert.False(platform.IsAbsent(path));
    }

    [Fact]
    public async Task OnlyAnEndedProcessIsAbsent()
    {
        using var child = new ChildProcess(["wait"]);
        Assert.Equal(ChildRoles.Held, await child.ReadLineAsync());
        int id = child.Id;
        Assert.False(platform.ProvesProcessAbsent(id));
        Assert.False(platform.ProvesProcessAbsent(Environment.ProcessId));

        await child.KillAsync();

        // The system may keep the number until the last handle is closed.
        child.Dispose();
        Assert.True(await BecomesAbsentAsync(id));
    }

    [Fact]
    public void TheFolderIsOnASupportedLocalDrive()
    {
        Assert.True(SessionFolders.IsTrusted(platform, folder));
        Assert.True(platform.FreeBytes(folder) > 0);
    }

    private async Task<bool> BecomesAbsentAsync(int id)
    {
        for (int i = 0; i < 100 && !platform.ProvesProcessAbsent(id); i++)
            await Task.Delay(100);
        return platform.ProvesProcessAbsent(id);
    }
}
