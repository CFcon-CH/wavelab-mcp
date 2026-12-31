using System.Runtime.Versioning;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Ownership.MacOS;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>Run on the macOS runner only. Elsewhere they end at once and prove nothing.</summary>
[SupportedOSPlatform("macos")]
public sealed class MacPlatformTests : IDisposable
{
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly TempFolders temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void TheLockIsNamedAfterTheLoginSession()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        Assert.Equal("100017.lock", MacPlatform.SessionLock(0, 100017));
        Assert.Throws<InvalidOperationException>(() => MacPlatform.SessionLock(0, 0));
        Assert.Throws<InvalidOperationException>(() => MacPlatform.SessionLock(-60500, 100017));
    }

    [Fact]
    public async Task AChildProcessIsInTheSameLoginSession()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var child = new ChildProcess(["own", temp.Root, temp.Version]);
        Assert.Equal(ChildRoles.Held, await child.ReadLineAsync());

        int status = MacNative.SessionGetInfo(MacNative.CallerSession, out uint session, out _);

        string file = Assert.Single(Directory.GetFiles(temp.Folders.Ownership));
        Assert.Equal(MacPlatform.SessionLock(status, session), Path.GetFileName(file));
        await child.FinishAsync();
    }

    /// <summary>The session numbers are made up. Two real logins remain open for GB.</summary>
    [Fact]
    public void AnotherLoginSessionHasItsOwnOwnership()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        var platform = new MacPlatform();

        using var first = platform.Own(temp.Folders, "1.lock");
        using var second = platform.Own(temp.Folders, "2.lock");

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Throws<IOException>(() => platform.Own(temp.Folders, "1.lock"));
    }

    [Fact]
    public void FoldersAndFilesAreForTheUserOnly()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var ownership = new SessionOwnership(FaultyPlatform.Real, temp.Folders);
        Assert.Null(ownership.Acquire());

        Assert.Equal(PrivateFile | UnixFileMode.UserExecute, File.GetUnixFileMode(temp.Folders.Journal));
        Assert.Equal(PrivateFile | UnixFileMode.UserExecute, File.GetUnixFileMode(temp.Folders.Ownership));
        Assert.Equal(PrivateFile, File.GetUnixFileMode(Assert.Single(Directory.GetFiles(temp.Folders.Ownership))));
    }

    [Fact]
    public void AFolderOpenToOthersGivesNoOwnership()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Directory.CreateDirectory(temp.Folders.Ownership);
        File.SetUnixFileMode(temp.Folders.Ownership, PrivateFile | UnixFileMode.UserExecute | UnixFileMode.GroupRead);
        using var ownership = new SessionOwnership(FaultyPlatform.Real, temp.Folders);

        Assert.Equal(ErrorCode.SessionInUse, ownership.Acquire());
        Assert.Empty(Directory.GetFiles(temp.Folders.Ownership));
    }

    /// <summary>With the locks of .NET switched off only the call of the bridge itself is left.</summary>
    [Fact]
    public async Task TheLockDoesNotDependOnDotNet()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Directory.CreateDirectory(temp.Root);
        using var child = new ChildProcess(["lock-twice", Path.Combine(temp.Root, "file")], ("DOTNET_SYSTEM_IO_DISABLEFILELOCKING", "1"));

        Assert.Equal(ChildRoles.Refused, await child.ReadLineAsync());
        await child.FinishAsync();
    }

    [Fact]
    public void AFailedSyncIsReported()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        using var device = new FileStream("/dev/null", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        Assert.Throws<IOException>(() => FaultyPlatform.Real.Flush(device));
    }

    [Fact]
    public void ALinkWithoutATargetIsNotAbsent()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Directory.CreateDirectory(temp.Root);
        string link = Path.Combine(temp.Root, "link");
        File.CreateSymbolicLink(link, Path.Combine(temp.Root, "missing"));

        Assert.False(FaultyPlatform.Real.IsAbsent(link));
    }

    [Fact]
    public void AProcessOfAnotherUserIsNotAbsent()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        Assert.False(FaultyPlatform.Real.ProvesProcessAbsent(1));
    }
}
