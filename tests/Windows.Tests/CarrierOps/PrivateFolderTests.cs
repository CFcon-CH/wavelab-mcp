using System.Security.AccessControl;
using System.Security.Principal;
using WaveLab.Mcp.Windows.CarrierOps;

namespace WaveLab.Mcp.Windows.Tests.CarrierOps;

public sealed class PrivateFolderTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("wavelab-r1-").FullName;

    [Fact]
    public void OnlyTheUserAndTheSystemHaveAccess()
    {
        string parent = Path.Combine(root, "orders");
        string folder = Path.Combine(parent, "one");
        using var held = PrivateFolder.Create(folder)!;
        string file = Path.Combine(folder, "file");
        File.WriteAllBytes(file, [1]);

        Assert.True(new DirectoryInfo(folder).GetAccessControl().AreAccessRulesProtected);
        using var user = WindowsIdentity.GetCurrent();
        string[] expected = [.. new[] { user.User!.Value, "S-1-5-18" }.Order(StringComparer.Ordinal)];
        Assert.Equal(expected, Accounts(new DirectoryInfo(parent).GetAccessControl()));
        Assert.Equal(expected, Accounts(new DirectoryInfo(folder).GetAccessControl()));
        Assert.Equal(expected, Accounts(new FileInfo(file).GetAccessControl()));
    }

    [Fact]
    public void AnExistingEmptyFolderIsRefusedAndStaysAsItIs()
    {
        string before = new DirectoryInfo(root).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        Assert.Null(PrivateFolder.Create(root));
        Assert.Equal(before, new DirectoryInfo(root).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Theory]
    [InlineData("link")]
    [InlineData("link/orders")]
    [InlineData("link/missing/orders")]
    public void CreatesNothingBehindALink(string parent)
    {
        string foreign = Directory.CreateDirectory(Path.Combine(root, "foreign")).FullName;
        string kept = Path.Combine(Directory.CreateDirectory(Path.Combine(foreign, "orders")).FullName, "kept");
        File.WriteAllBytes(kept, [1]);
        string[] before = Tree(foreign);
        Directory.CreateSymbolicLink(Path.Combine(root, "link"), foreign);

        Assert.Null(PrivateFolder.Create(Path.GetFullPath(Path.Combine(root, parent, "one"))));
        Assert.Equal(before, Tree(foreign));
    }

    [Fact]
    public void CreatesNothingBelowAFile()
    {
        string file = Path.Combine(root, "file");
        File.WriteAllBytes(file, [1]);
        Assert.Throws<IOException>(() => PrivateFolder.Create(Path.Combine(file, "one")));
        Assert.Equal([1], File.ReadAllBytes(file));
    }

    /// <summary>No file is open here: the open folder alone keeps its path, for every program.</summary>
    [Fact]
    public void NeitherTheFolderNorAParentCanBeMovedWhileItIsHeld()
    {
        string orders = Path.Combine(root, "top", "orders");
        string folder = Path.Combine(orders, "one");
        using var held = PrivateFolder.Create(folder)!;
        string[] places = [folder, orders, Path.Combine(root, "top")];
        Assert.All(places, place => Assert.Throws<IOException>(() => Directory.Move(place, place + "-moved")));
        Assert.Throws<IOException>(() => Directory.Delete(folder));

        // Other programs can still work inside by the path.
        string path = Path.Combine(folder, "file");
        File.WriteAllBytes(path + ".new", [1]);
        File.Move(path + ".new", path);
        Assert.Equal([path], Directory.GetFileSystemEntries(folder));

        held.Dispose();
        Assert.All(places, place =>
        {
            Directory.Move(place, place + "-moved");
            Directory.Move(place + "-moved", place);
        });
        Assert.Throws<ObjectDisposedException>(() => held.CreateFile("late"));
        Assert.True(held.Remove(name => name == "file"));
        Assert.Empty(Directory.GetFileSystemEntries(orders));
    }

    [Fact]
    public void RemovesItsOwnFilesAndTheFolderOnceItIsEmpty()
    {
        string folder = Path.Combine(root, "orders", "one");
        using var held = PrivateFolder.Create(folder)!;
        string own = Path.Combine(folder, "own");
        string unknown = Path.Combine(folder, "unknown");
        File.WriteAllBytes(own, [1]);
        File.WriteAllBytes(unknown, [1]);
        Assert.False(held.Remove(name => name == "own"));
        Assert.Equal([unknown], Directory.GetFileSystemEntries(folder));

        Assert.True(held.Remove(_ =>
        {
            Assert.Throws<IOException>(() => Directory.Move(folder, folder + "-moved"));
            return true;
        }));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "orders")));
        Assert.Throws<IOException>(() => held.Remove(_ => true));
    }

    [Fact]
    public void AFileInUseStaysButDoesNotKeepTheOthers()
    {
        string folder = Path.Combine(root, "one");
        using var held = PrivateFolder.Create(folder)!;
        string used = Path.Combine(folder, "a");
        File.WriteAllBytes(used, [1]);
        File.WriteAllBytes(Path.Combine(folder, "b"), [1]);
        using (File.OpenRead(used))
        {
            Assert.False(held.Remove(_ => true));
            Assert.Equal([used], Directory.GetFileSystemEntries(folder));
        }
        Assert.True(held.Remove(_ => true));
    }

    [Fact]
    public void KeepsLinksAndFoldersInside()
    {
        string folder = Path.Combine(root, "one");
        using var held = PrivateFolder.Create(folder)!;
        string outside = Path.Combine(root, "outside");
        File.WriteAllBytes(outside, [1]);
        File.CreateSymbolicLink(Path.Combine(folder, "link"), outside);
        Directory.CreateDirectory(Path.Combine(folder, "folder"));
        string[] before = Tree(folder);
        Assert.False(held.Remove(_ => true));
        Assert.Equal(before, Tree(folder));
        Assert.Equal([1], File.ReadAllBytes(outside));
    }

    [Fact]
    public void WritesLocksAndReadsInItsFolder()
    {
        string folder = Path.Combine(root, "orders", "one");
        using var held = PrivateFolder.Create(folder)!;
        string path = Path.Combine(folder, "file");
        Assert.Throws<FileNotFoundException>(() => held.ReadFile("file", FileShare.None));
        using (var written = held.CreateFile("file")!)
        {
            written.Write([1, 2, 3]);
            Assert.Throws<IOException>(() => held.ReadFile("file", FileShare.ReadWrite));
        }
        Assert.Null(held.CreateFile("file"));

        using (var locked = held.ReadFile("file", FileShare.Read)!)
        {
            Assert.Equal(3, locked.Length);
            Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
            Assert.Throws<IOException>(() => held.ReadFile("file", FileShare.None));
            Assert.Throws<IOException>(() => File.WriteAllBytes(path, [9]));
            Assert.Throws<IOException>(() => File.Delete(path));
        }
        using (var alone = held.ReadFile("file", FileShare.None)!)
        {
            byte[] content = new byte[3];
            alone.ReadExactly(content);
            Assert.Equal([1, 2, 3], content);
            Assert.Throws<IOException>(() => File.ReadAllBytes(path));
        }
        Assert.True(held.Remove(name => name == "file"));
    }

    /// <summary>Possible once the hold has ended. Two of the links lead to the very folder that was created.</summary>
    [Theory]
    [InlineData("another folder")]
    [InlineData("link")]
    [InlineData("link to its folder")]
    [InlineData("parent link")]
    public void RemovesNothingOnceThePathHasChanged(string change)
    {
        string orders = Path.Combine(root, "orders");
        string folder = Path.Combine(orders, "one");
        using var held = PrivateFolder.Create(folder)!;
        held.Dispose();
        string moved = Path.Combine(root, "moved");
        Directory.Move(change == "parent link" ? orders : folder, moved);
        if (change == "another folder")
            Directory.CreateDirectory(folder);
        else if (change == "link")
            Directory.CreateSymbolicLink(folder, Directory.CreateDirectory(Path.Combine(root, "foreign")).FullName);
        else
            Directory.CreateSymbolicLink(change == "parent link" ? orders : folder, moved);
        string existing = Path.Combine(folder, "existing");
        File.WriteAllBytes(existing, [1]);
        string[] before = Tree(root);

        bool called = false;
        Assert.False(held.Remove(_ => called = true));
        Assert.False(called);
        Assert.Equal(before, Tree(root));
        Assert.Equal([1], File.ReadAllBytes(existing));
    }

    [Fact]
    public void NeverUsesALinkOrAFolderAsAFile()
    {
        string folder = Path.Combine(root, "one");
        using var held = PrivateFolder.Create(folder)!;
        string outside = Path.Combine(root, "outside");
        File.WriteAllBytes(outside, [1]);
        File.CreateSymbolicLink(Path.Combine(folder, "link"), outside);
        File.CreateSymbolicLink(Path.Combine(folder, "dangling"), Path.Combine(root, "missing"));
        Directory.CreateDirectory(Path.Combine(folder, "folder"));
        string[] before = Tree(root);
        Assert.All(["link", "dangling", "folder"], name =>
        {
            Assert.Null(held.CreateFile(name));
            Assert.Null(held.ReadFile(name, FileShare.Read));
        });
        Assert.Equal(before, Tree(root));
        Assert.Equal([1], File.ReadAllBytes(outside));
    }

    [Fact]
    public void AnotherEmptyFolderAtTheSamePathStays()
    {
        string folder = Path.Combine(root, "one");
        using var first = PrivateFolder.Create(folder)!;
        first.Dispose();
        Directory.Delete(folder);
        PrivateFolder.Create(folder)!.Dispose();
        Assert.False(first.Remove(_ => true));
        Assert.True(Directory.Exists(folder));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static string[] Tree(string folder) =>
        [.. Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    private static IEnumerable<string> Accounts(FileSystemSecurity security) =>
        security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference.Value}{(rule.AccessControlType == AccessControlType.Allow ? "" : " denied")}")
            .Order(StringComparer.Ordinal);
}
