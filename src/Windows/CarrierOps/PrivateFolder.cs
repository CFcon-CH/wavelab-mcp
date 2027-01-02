using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace WaveLab.Mcp.Windows.CarrierOps;

[SupportedOSPlatform("windows")]
public static class PrivateFolder
{
    /// <summary>
    /// Creates a folder and its missing parents for the current user and the system only, without inherited rights. An existing
    /// folder stays as it is.
    /// </summary>
    public static void Create(string path)
    {
        using var user = WindowsIdentity.GetCurrent();
        var access = new DirectorySecurity();
        access.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        access.AddAccessRule(FullAccess(user.User!));
        access.AddAccessRule(FullAccess(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)));
        access.CreateDirectory(path);
    }

    private static FileSystemAccessRule FullAccess(SecurityIdentifier account) => new(account, FileSystemRights.FullControl,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);
}
