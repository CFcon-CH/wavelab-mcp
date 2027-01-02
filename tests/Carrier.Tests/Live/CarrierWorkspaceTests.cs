using WaveLab.Mcp.Carrier.Live;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Tests.Live;

public sealed class CarrierWorkspaceTests : IDisposable
{
    private static readonly byte[] Content = [1, 2, 3];
    private readonly LiveFolders folders = new();

    [Fact]
    public void CreatesAnEmptyFolderNamedAfterTheOrder()
    {
        var workspace = folders.Create();
        Assert.Equal(folders.Target, workspace.Folder);
        Assert.Empty(Directory.GetFileSystemEntries(workspace.Folder));
        Assert.All([workspace.CarrierFile, workspace.ScriptFile, workspace.ResponseFile],
            path => Assert.Equal(workspace.Folder, Path.GetDirectoryName(path)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefusesAnExistingTarget(bool isFolder)
    {
        string kept = isFolder ? Path.Combine(folders.Target, "carrier.wav") : folders.Target;
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.WriteAllBytes(kept, Content);
        RefusesWithoutCreating(ErrorCode.Conflict);
        Assert.Equal(Content, File.ReadAllBytes(kept));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("target")]
    [InlineData("dangling")]
    public void RefusesARedirectedPath(string where)
    {
        string elsewhere = Path.Combine(folders.Base, "elsewhere");
        string link = where == "orders" ? folders.Root : folders.Target;
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        if (where != "dangling")
            Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(link, elsewhere);
        RefusesWithoutCreating(ErrorCode.Conflict);
        Assert.True(where == "dangling" || Directory.GetFileSystemEntries(elsewhere).Length == 0);
    }

    [Fact]
    public void RefusesAnEmptyFolderThatSomebodyElseCreatedMeanwhile()
    {
        Assert.Equal(ErrorCode.Conflict, folders.TryCreate(out var workspace, path =>
        {
            Directory.CreateDirectory(path);
            return null; // The system says that the name is taken.
        }));
        Assert.Null(workspace);
        Assert.Empty(Directory.GetFileSystemEntries(folders.Target));
    }

    [Fact]
    public void RefusesAPathThatWasRedirectedMeanwhile()
    {
        string elsewhere = Directory.CreateDirectory(Path.Combine(folders.Base, "elsewhere")).FullName;
        Directory.CreateDirectory(folders.Root);
        Assert.Equal(ErrorCode.Conflict, folders.TryCreate(out var workspace, path =>
        {
            Directory.CreateSymbolicLink(path, elsewhere);
            return folders.Identity;
        }));
        Assert.Null(workspace);
    }

    [Fact]
    public void ReportsARefusalOfTheSystem()
    {
        Assert.Equal(ErrorCode.NotDispatched, folders.TryCreate(out _, _ => throw new UnauthorizedAccessException()));
        Assert.Equal(ErrorCode.NotDispatched, folders.TryCreate(out _, _ => throw new IOException()));
        var workspace = folders.Create();
        Directory.Delete(workspace.Folder);
        Assert.Equal(ErrorCode.NotDispatched, workspace.WriteCarrier(Content));
    }

    [Fact]
    public void WritesEachFileOnceAndKeepsExistingOnes()
    {
        var workspace = folders.Create();
        Assert.Null(workspace.WriteCarrier(Content));
        Assert.Null(workspace.WriteScript(Content));
        Assert.Null(workspace.ExpectResponse());
        Assert.Equal(ErrorCode.Conflict, workspace.WriteCarrier([9]));
        Assert.Equal(ErrorCode.Conflict, workspace.WriteScript([9]));
        Assert.Equal(Content, File.ReadAllBytes(workspace.CarrierFile));
        Assert.Equal(Content, File.ReadAllBytes(workspace.ScriptFile));
    }

    [Fact]
    public void CleansUpRecordedFilesAndBothByProducts()
    {
        var workspace = folders.Create();
        Assert.Null(workspace.WriteCarrier(Content));
        Assert.Null(workspace.WriteScript(Content));
        Assert.Null(workspace.ExpectResponse());
        File.WriteAllBytes(workspace.ResponseFile, Content);
        string[] byProducts = ["carrier.wav.vs", "7db6376381ad2e01.$$$"];
        foreach (string name in byProducts)
        {
            File.WriteAllBytes(Path.Combine(workspace.Folder, name), Content);
            File.WriteAllBytes(Path.Combine(folders.Root, name), Content);
        }

        Assert.True(workspace.CleanUp());
        Assert.False(Directory.Exists(workspace.Folder));
        Assert.Equal(byProducts.Order(StringComparer.Ordinal),
            Directory.GetFileSystemEntries(folders.Root).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        Assert.True(workspace.CleanUp());
    }

    [Theory]
    [InlineData("other.wav.vs")]
    [InlineData("response.wav")]
    [InlineData("order.js")]
    [InlineData("notes.txt")]
    public void KeepsUnknownFilesAndTheirFolder(string name)
    {
        var workspace = folders.Create();
        Assert.Null(workspace.WriteCarrier(Content));
        string unknown = Path.Combine(workspace.Folder, name);
        File.WriteAllBytes(unknown, Content);
        Assert.False(workspace.CleanUp());
        Assert.Equal([unknown], Directory.GetFileSystemEntries(workspace.Folder));
    }

    [Fact]
    public void KeepsFoldersAndLinksWithTheNameOfAByProduct()
    {
        var workspace = folders.Create();
        string outside = Path.Combine(folders.Base, "outside");
        File.WriteAllBytes(outside, Content);
        Directory.CreateDirectory(Path.Combine(workspace.Folder, "a.$$$"));
        File.CreateSymbolicLink(Path.Combine(workspace.Folder, "b.$$$"), outside);
        Assert.False(workspace.CleanUp());
        Assert.Equal(2, Directory.GetFileSystemEntries(workspace.Folder).Length);
        Assert.Equal(Content, File.ReadAllBytes(outside));
    }

    [Fact]
    public void NeverCleansUpBehindALink()
    {
        var workspace = folders.Create();
        Assert.Null(workspace.WriteCarrier(Content));
        string moved = Path.Combine(folders.Base, "moved");
        Directory.Move(workspace.Folder, moved);
        Directory.CreateSymbolicLink(workspace.Folder, moved);
        Assert.False(workspace.CleanUp());
        Assert.Equal(Content, File.ReadAllBytes(Path.Combine(moved, "carrier.wav")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NeverCleansUpAnotherFolderAtTheSamePath(bool isEmpty)
    {
        var workspace = folders.Create();
        Assert.Null(workspace.WriteCarrier(Content));
        Directory.Move(workspace.Folder, Path.Combine(folders.Base, "moved"));
        Directory.CreateDirectory(workspace.Folder);
        folders.Identity = "second";
        string[] kept = isEmpty ? [] : [workspace.CarrierFile];
        foreach (string path in kept)
            File.WriteAllBytes(path, Content);
        Assert.False(workspace.CleanUp());
        Assert.Equal(kept, Directory.GetFileSystemEntries(workspace.Folder));
        Assert.All(kept, path => Assert.Equal(Content, File.ReadAllBytes(path)));
    }

    [Fact]
    public void AFileInUseStaysButDoesNotKeepTheOthers()
    {
        if (!OperatingSystem.IsWindows())
            return; // Only Windows refuses to delete an open file.
        var workspace = folders.Create();
        Assert.Null(workspace.WriteCarrier(Content));
        Assert.Null(workspace.WriteScript(Content));
        using (File.OpenRead(workspace.CarrierFile))
        {
            Assert.False(workspace.CleanUp());
            Assert.Equal([workspace.CarrierFile], Directory.GetFileSystemEntries(workspace.Folder));
        }
        Assert.True(workspace.CleanUp());
    }

    [Fact]
    public void BlocksAtTheNumberOfLeftoversAndDeletesNone()
    {
        for (int i = 1; i < CarrierWorkspace.MaxLeftovers; i++)
            Directory.CreateDirectory(Path.Combine(folders.Root, $"left-{i}"));
        Assert.False(CarrierWorkspace.IsBlocked(folders.Root));
        Assert.True(folders.Create().CleanUp());

        Directory.CreateDirectory(Path.Combine(folders.Root, "last"));
        Assert.True(CarrierWorkspace.IsBlocked(folders.Root));
        RefusesWithoutCreating(ErrorCode.NotDispatched);
        Assert.Equal(CarrierWorkspace.MaxLeftovers, Directory.GetDirectories(folders.Root).Length);
    }

    [Fact]
    public void BlocksAtTheSizeOfAllLeftovers()
    {
        string deep = Directory.CreateDirectory(Path.Combine(folders.Root, "left", "deep")).FullName;
        using var file = new FileStream(Path.Combine(deep, "big"), FileMode.CreateNew);
        file.SetLength(CarrierWorkspace.MaxLeftoverBytes - 1);
        Assert.False(CarrierWorkspace.IsBlocked(folders.Root));
        file.SetLength(CarrierWorkspace.MaxLeftoverBytes);
        Assert.True(CarrierWorkspace.IsBlocked(folders.Root));
    }

    [Fact]
    public void AMissingRootHasNoLeftovers() => Assert.False(CarrierWorkspace.IsBlocked(folders.Root));

    public void Dispose() => folders.Dispose();

    private void RefusesWithoutCreating(ErrorCode expected)
    {
        bool called = false;
        Assert.Equal(expected, folders.TryCreate(out var workspace, _ =>
        {
            called = true;
            return folders.Identity;
        }));
        Assert.Null(workspace);
        Assert.False(called);
    }
}
