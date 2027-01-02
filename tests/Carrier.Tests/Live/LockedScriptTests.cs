using WaveLab.Mcp.Carrier.Live;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Tests.Live;

public sealed class LockedScriptTests : IDisposable
{
    private static readonly byte[] Script = "abc"u8.ToArray();
    private readonly LiveFolders folders = new();
    private readonly CarrierWorkspace workspace;

    public LockedScriptTests()
    {
        workspace = folders.Create();
        Assert.Null(workspace.WriteScript(Script));
    }

    [Fact]
    public void HoldsTheScriptWithItsHashWhileOthersRead()
    {
        Assert.Null(LockedScript.Open(workspace, Script, out var script));
        using (script)
        {
            // The published test value of SHA-256 for "abc".
            Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", script!.Sha256);
            using var reader = new FileStream(workspace.ScriptFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.Equal('a', reader.ReadByte());
        }
        Assert.True(workspace.CleanUp());
    }

    [Fact]
    public void RefusesWritingDeletingAndRenamingUntilTheEnd()
    {
        if (!OperatingSystem.IsWindows())
            return; // Other systems have only advisory locks.
        Assert.Null(LockedScript.Open(workspace, Script, out var script));
        using (script)
        {
            Assert.Throws<IOException>(() => new FileStream(workspace.ScriptFile, FileMode.Open, FileAccess.Write, FileShare.ReadWrite));
            Assert.Throws<IOException>(() => File.Delete(workspace.ScriptFile));
            Assert.Throws<IOException>(() => File.Move(workspace.ScriptFile, workspace.ScriptFile + ".old"));
            Assert.Throws<IOException>(() => Directory.Move(workspace.Folder, workspace.Folder + ".old"));
            Assert.False(workspace.CleanUp());
        }
        File.WriteAllBytes(workspace.ScriptFile, [1]);
    }

    [Fact]
    public void RefusesAChangedScriptAndReleasesIt()
    {
        File.WriteAllText(workspace.ScriptFile, "abd");
        Assert.Equal(ErrorCode.Conflict, LockedScript.Open(workspace, Script, out var script));
        Assert.Null(script);
        using var free = new FileStream(workspace.ScriptFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void RefusesAMissingScript()
    {
        File.Delete(workspace.ScriptFile);
        Assert.Equal(ErrorCode.NotDispatched, LockedScript.Open(workspace, Script, out var script));
        Assert.Null(script);
    }

    [Fact]
    public void RefusesALinkInPlaceOfTheScript()
    {
        string outside = Path.Combine(folders.Base, "outside.js");
        File.Move(workspace.ScriptFile, outside);
        File.CreateSymbolicLink(workspace.ScriptFile, outside);
        Assert.Equal(ErrorCode.Conflict, LockedScript.Open(workspace, Script, out var script));
        Assert.Null(script);
    }

    public void Dispose() => folders.Dispose();
}
