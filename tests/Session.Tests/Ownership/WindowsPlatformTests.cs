using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Ownership.Windows;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>Run on the Windows runner only. Elsewhere they end at once and prove nothing.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPlatformTests : IDisposable
{
    private readonly TempFolders temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void TheMutexBelongsToThisUserAndLoginSession()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var user = WindowsIdentity.GetCurrent();

        Assert.Equal($@"Local\CFcon.WaveLabMcp.{user.User!.Value}.13", WindowsPlatform.MutexName("13"));
    }

    [Fact]
    public void AnotherObjectWithTheNameIsNoOwnership()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var foreign = new EventWaitHandle(false, EventResetMode.ManualReset, WindowsPlatform.MutexName(temp.Version));
        using var ownership = new SessionOwnership(FaultyPlatform.Real, temp.Folders);

        Assert.Equal(ErrorCode.SessionInUse, ownership.Acquire());
    }

    [Fact]
    public void ARefusedBridgeKeepsNoHandle()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var platform = new WindowsPlatform();
        var owner = platform.TryOwn(temp.Folders);
        Assert.NotNull(owner);
        Assert.Null(platform.TryOwn(temp.Folders));

        owner.Dispose();

        // With a handle left over the name would still exist and nobody could create it.
        using var next = platform.TryOwn(temp.Folders);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task AFileHeldByAnotherProgramIsBusy()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Directory.CreateDirectory(temp.Folders.Journal);
        string source = Path.Combine(temp.Folders.Journal, "source");
        string target = Path.Combine(temp.Folders.Journal, "target");
        await File.WriteAllTextAsync(source, "content");
        using var holder = new ChildProcess(["hold", source]);
        Assert.Equal(ChildRoles.Held, await holder.ReadLineAsync());

        Assert.Equal(RenameOutcome.Busy, FaultyPlatform.Real.Rename(source, target));
        await holder.FinishAsync();
        Assert.Equal(RenameOutcome.Done, FaultyPlatform.Real.Rename(source, target));
    }

    [Fact]
    public void AMissingFolderIsNoProofForAMissingFile()
    {
        if (!OperatingSystem.IsWindows())
            return;

        Assert.False(FaultyPlatform.Real.IsAbsent(Path.Combine(temp.Root, "missing", "file")));
    }

    [Theory]
    [InlineData(18, new[] { 10, 20 }, 30, true)]
    [InlineData(18, new[] { 10, 20 }, 20, false)]
    [InlineData(18, new[] { 20 }, 30, false)]
    [InlineData(6, new[] { 10, 20 }, 30, false)]
    [InlineData(6, new int[0], 30, false)]
    public void OnlyACompleteListProvesThatAProcessIsAbsent(int lastError, int[] found, int processId, bool absent)
    {
        if (!OperatingSystem.IsWindows())
            return;

        Assert.Equal(absent, WindowsPlatform.ListProvesAbsent(found.ToHashSet(), lastError, ownId: 10, processId));
    }

    [Fact]
    public async Task InTheProfileOnlyTheUserAndTheSystemHaveAccess()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), $"wavelab-s2b-{Guid.NewGuid():N}");
        var folders = new SessionFolders(root, temp.Version);
        try
        {
            FaultyPlatform.Real.CreateFolder(folders.Journal);
            await FaultyPlatform.Real.Open(folders.JournalFile, FileMode.CreateNew).DisposeAsync();
            using var user = WindowsIdentity.GetCurrent();
            HashSet<string> expected = [user.User!.Value, "S-1-5-18", "S-1-5-32-544"];

            var allowed = new FileInfo(folders.JournalFile).GetAccessControl()
                .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Where(rule => rule.AccessControlType == AccessControlType.Allow).Select(rule => rule.IdentityReference.Value);

            Assert.Subset(expected, allowed.ToHashSet());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
