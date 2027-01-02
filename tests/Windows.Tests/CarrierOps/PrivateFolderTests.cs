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

    [Fact]
    public void RemovesItsOwnFolderOnceItIsEmpty()
    {
        string folder = Path.Combine(root, "one");
        string file = Path.Combine(folder, "file");
        string identity = PrivateFolder.Create(folder)!;
        File.WriteAllBytes(file, [1]);
        int calls = 0;
        Assert.False(PrivateFolder.Remove(folder, identity, () => calls++));
        Assert.True(File.Exists(file));

        Assert.True(PrivateFolder.Remove(folder, identity, () =>
        {
            Assert.Throws<IOException>(() => Directory.Move(folder, folder + "-moved"));
            foreach (string path in Directory.GetFiles(folder))
                File.Delete(path);
        }));
        Assert.False(Directory.Exists(folder));
        Assert.Throws<IOException>(() => PrivateFolder.Remove(folder, identity, () => calls++));
        Assert.Equal(1, calls);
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
        Assert.False(PrivateFolder.Remove(folder, identity, () => called = true));
        Assert.False(called);
        Assert.Equal(kept, Directory.GetFileSystemEntries(folder));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static IEnumerable<string> Accounts(FileSystemSecurity security) =>
        security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference.Value}{(rule.AccessControlType == AccessControlType.Allow ? "" : " denied")}")
            .Order(StringComparer.Ordinal);
}
