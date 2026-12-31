namespace WaveLab.Mcp.Session.Setup;

/// <summary>There is no implementation in the product: for an existing user account nothing local can prove this.</summary>
public interface IFirstInstallationProof
{
    /// <summary>True only for positive evidence. Missing traces and a confirmation by the user are none.</summary>
    Task<bool> ProveAsync();
}
