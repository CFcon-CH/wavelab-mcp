namespace WaveLab.Mcp.App.Clients;

internal enum ClientOutcome
{
    /// <summary>First on purpose: a value nobody set must never read as a success.</summary>
    Unclear,
    Added,
    Removed,

    /// <summary>The entry was already gone.</summary>
    Gone,

    /// <summary>This program has no proof that it added an entry.</summary>
    NoProof,

    /// <summary>The entry is not the one this program added.</summary>
    Changed,
    Taken,
    Unreadable,

    /// <summary>The command of the client ran without effect.</summary>
    Refused,
    CommandMissing,

    /// <summary>An environment variable moves the settings to another place.</summary>
    Redirected,

    /// <summary>A copy of the settings could not be deleted.</summary>
    CopyLeft,
    DesktopNotAnswered,
    DesktopTaken,
    DesktopUnsure,
}

/// <param name="Path">The file or folder the outcome is about.</param>
/// <param name="Backup">Copy of the settings from before the change.</param>
internal sealed record ClientResult(ClientOutcome Outcome, string? Path = null, string? Backup = null);

/// <summary>What the user found in both lists of Claude Desktop. The highest value of several answers counts.</summary>
internal enum DesktopAnswer
{
    Absent = -1,
    NotAnswered = 0,
    Unsure = 1,
    Present = 2,
}
