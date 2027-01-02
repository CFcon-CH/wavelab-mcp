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
        Assert.NotNull(PrivateFolder.Create(folder));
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

    [Fact]
    public void RemovesItsOwnFilesAndTheFolderOnceItIsEmpty()
    {
        string folder = Path.Combine(root, "orders", "one");
        string identity = PrivateFolder.Create(folder)!;
        string own = Path.Combine(folder, "own");
        string unknown = Path.Combine(folder, "unknown");
        File.WriteAllBytes(own, [1]);
        File.WriteAllBytes(unknown, [1]);
        Assert.False(PrivateFolder.Remove(folder, identity, name => name == "own"));
        Assert.Equal([unknown], Directory.GetFileSystemEntries(folder));

        Assert.True(PrivateFolder.Remove(folder, identity, _ =>
        {
            Assert.Throws<IOException>(() => Directory.Move(folder, folder + "-moved"));
            return true;
        }));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "orders")));
        Assert.Throws<IOException>(() => PrivateFolder.Remove(folder, identity, _ => true));
    }

    [Fact]
    public void AFileInUseStaysButDoesNotKeepTheOthers()
    {
        string folder = Path.Combine(root, "one");
        string identity = PrivateFolder.Create(folder)!;
        string used = Path.Combine(folder, "a");
        File.WriteAllBytes(used, [1]);
        File.WriteAllBytes(Path.Combine(folder, "b"), [1]);
        using (File.OpenRead(used))
        {
            Assert.False(PrivateFolder.Remove(folder, identity, _ => true));
            Assert.Equal([used], Directory.GetFileSystemEntries(folder));
        }
        Assert.True(PrivateFolder.Remove(folder, identity, _ => true));
    }

    [Fact]
    public void KeepsLinksAndFoldersInside()
    {
        string folder = Path.Combine(root, "one");
        string identity = PrivateFolder.Create(folder)!;
        string outside = Path.Combine(root, "outside");
        File.WriteAllBytes(outside, [1]);
        File.CreateSymbolicLink(Path.Combine(folder, "link"), outside);
        Directory.CreateDirectory(Path.Combine(folder, "folder"));
        string[] before = Tree(folder);
        Assert.False(PrivateFolder.Remove(folder, identity, _ => true));
        Assert.Equal(before, Tree(folder));
        Assert.Equal([1], File.ReadAllBytes(outside));
    }

    /// <summary>The identity alone does not help here: behind the link is the very folder that was created.</summary>
    [Fact]
    public void RemovesNothingBehindALink()
    {
        string orders = Path.Combine(root, "orders");
        string folder = Path.Combine(orders, "one");
        string identity = PrivateFolder.Create(folder)!;
        File.WriteAllBytes(Path.Combine(folder, "own"), [1]);
        string moved = Path.Combine(root, "moved");
        Directory.Move(orders, moved);
        string[] before = Tree(moved);
        Directory.CreateSymbolicLink(orders, moved);

        Assert.False(PrivateFolder.Remove(folder, identity, _ => true));
        Assert.Equal(before, Tree(moved));
    }

    [Fact]
    public void WritesLocksAndReadsInItsFolder()
    {
        string orders = Path.Combine(root, "orders");
        string folder = Path.Combine(orders, "one");
        string identity = PrivateFolder.Create(folder)!;
        string path = Path.Combine(folder, "file");
        Assert.Throws<FileNotFoundException>(() => PrivateFolder.ReadFile(folder, identity, "file", FileShare.None));
        using (var written = PrivateFolder.CreateFile(folder, identity, "file")!)
        {
            written.Write([1, 2, 3]);
            Assert.Throws<IOException>(() => PrivateFolder.ReadFile(folder, identity, "file", FileShare.ReadWrite));
        }
        Assert.Null(PrivateFolder.CreateFile(folder, identity, "file"));

        using (var locked = PrivateFolder.ReadFile(folder, identity, "file", FileShare.Read)!)
        {
            Assert.Equal(3, locked.Length);
            Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
            Assert.Throws<IOException>(() => PrivateFolder.ReadFile(folder, identity, "file", FileShare.None));
            Assert.Throws<IOException>(() => File.WriteAllBytes(path, [9]));
            Assert.Throws<IOException>(() => File.Delete(path));
            // So the path leads to this file as long as it is open.
            Assert.Throws<IOException>(() => Directory.Move(folder, folder + "-moved"));
            Assert.Throws<IOException>(() => Directory.Move(orders, orders + "-moved"));
        }
        using (var alone = PrivateFolder.ReadFile(folder, identity, "file", FileShare.None)!)
        {
            byte[] content = new byte[3];
            alone.ReadExactly(content);
            Assert.Equal([1, 2, 3], content);
            Assert.Throws<IOException>(() => File.ReadAllBytes(path));
        }
        Assert.True(PrivateFolder.Remove(folder, identity, name => name == "file"));
    }

    [Theory]
    [InlineData("another folder")]
    [InlineData("link")]
    [InlineData("link to its folder")]
    [InlineData("parent link")]
    public void WritesAndReadsNothingElsewhereOnceThePathHasChanged(string change)
    {
        string orders = Path.Combine(root, "orders");
        string folder = Path.Combine(orders, "one");
        string identity = PrivateFolder.Create(folder)!;
        string moved = Path.Combine(root, "moved");
        string foreign = Path.Combine(root, "foreign");
        Directory.Move(change == "parent link" ? orders : folder, moved);
        if (change == "another folder")
            Directory.CreateDirectory(folder);
        else if (change == "link")
            Directory.CreateSymbolicLink(folder, Directory.CreateDirectory(foreign).FullName);
        else
            Directory.CreateSymbolicLink(change == "parent link" ? orders : folder, moved);
        string existing = Path.Combine(folder, "existing");
        File.WriteAllBytes(existing, [1]);
        string[] before = Tree(root);

        Assert.Null(PrivateFolder.CreateFile(folder, identity, "new"));
        Assert.Null(PrivateFolder.ReadFile(folder, identity, "existing", FileShare.Read));
        Assert.Null(PrivateFolder.ReadFile(folder, identity, "missing", FileShare.Read));
        Assert.False(PrivateFolder.Remove(folder, identity, _ => true));
        Assert.Equal(before, Tree(root));
        Assert.Equal([1], File.ReadAllBytes(existing));
    }

    [Fact]
    public void NeverUsesALinkOrAFolderAsAFile()
    {
        string folder = Path.Combine(root, "one");
        string identity = PrivateFolder.Create(folder)!;
        string outside = Path.Combine(root, "outside");
        File.WriteAllBytes(outside, [1]);
        File.CreateSymbolicLink(Path.Combine(folder, "link"), outside);
        File.CreateSymbolicLink(Path.Combine(folder, "dangling"), Path.Combine(root, "missing"));
        Directory.CreateDirectory(Path.Combine(folder, "folder"));
        string[] before = Tree(root);
        Assert.All(["link", "dangling", "folder"], name =>
        {
            Assert.Null(PrivateFolder.CreateFile(folder, identity, name));
            Assert.Null(PrivateFolder.ReadFile(folder, identity, name, FileShare.Read));
        });
        Assert.Equal(before, Tree(root));
        Assert.Equal([1], File.ReadAllBytes(outside));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherFolderAtTheSamePathStaysAsItIs(bool isEmpty)
    {
        string folder = Path.Combine(root, "one");
        string identity = PrivateFolder.Create(folder)!;
        Directory.Delete(folder);
        Assert.NotEqual(identity, PrivateFolder.Create(folder));
        string[] kept = isEmpty ? [] : [Path.Combine(folder, "carrier.wav")];
        foreach (string path in kept)
            File.WriteAllBytes(path, [1]);

        bool called = false;
        Assert.False(PrivateFolder.Remove(folder, identity, _ => called = true));
        Assert.False(called);
        Assert.Equal(kept, Directory.GetFileSystemEntries(folder));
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
