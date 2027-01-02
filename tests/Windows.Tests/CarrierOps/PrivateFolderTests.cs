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
        PrivateFolder.Create(folder);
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
    public void AnExistingFolderStaysAsItIs()
    {
        string before = new DirectoryInfo(root).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        PrivateFolder.Create(root);
        Assert.Equal(before, new DirectoryInfo(root).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static IEnumerable<string> Accounts(FileSystemSecurity security) =>
        security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference.Value}{(rule.AccessControlType == AccessControlType.Allow ? "" : " denied")}")
            .Order(StringComparer.Ordinal);
}
