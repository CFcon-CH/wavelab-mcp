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

    /// <summary>The extension is created and opened. Whether it gets installed, only the user can see.</summary>
    Prepared,

    /// <summary>The extension is created, but the computer did not open it.</summary>
    NotOpened,

    /// <summary>The user has confirmed the installation.</summary>
    Confirmed,

    /// <summary>The file is missing or is not the one this program prepared, so there is no proof.</summary>
    NotConfirmed,

    /// <summary>The extension comes from this program.</summary>
    Own,

    /// <summary>The user still sees the extension or is not sure.</summary>
    StillThere,

    /// <summary>A file of this program could not be read, written or deleted.</summary>
    FileFailed,
}

/// <param name="Path">The file or folder the outcome is about.</param>
/// <param name="Backup">Copy of the settings from before the change.</param>
/// <param name="Extension">Name of the extension for Claude Desktop.</param>
internal sealed record ClientResult(ClientOutcome Outcome, string? Path = null, string? Backup = null, string? Extension = null);

/// <summary>What the user found in both lists of Claude Desktop. The highest value of several answers counts.</summary>
internal enum DesktopAnswer
{
    Absent = -1,
    NotAnswered = 0,
    Unsure = 1,
    Present = 2,
}
