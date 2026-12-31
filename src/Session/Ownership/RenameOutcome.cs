namespace WaveLab.Mcp.Session.Ownership;

/// <summary>What one rename reported. Except for <see cref="Done"/> the files decide what really happened.</summary>
public enum RenameOutcome
{
    /// <summary>First on purpose: a value nobody set must never read as success.</summary>
    Failed,

    /// <summary>Another program holds the file. The only failure that may be tried again.</summary>
    Busy,
    Done,
}
