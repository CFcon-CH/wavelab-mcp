namespace WaveLab.Mcp.Session.Setup;

/// <summary>Not implemented before B2.</summary>
public interface ISurroundingsCheck
{
    /// <summary>True only if no other bridge and no WaveLab runs, in any session and version. Unclear means false.</summary>
    Task<bool> AreClearAsync();
}
