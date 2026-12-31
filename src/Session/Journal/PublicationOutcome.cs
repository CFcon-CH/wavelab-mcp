namespace WaveLab.Mcp.Session.Journal;

/// <summary>What is known about a publication before anyone is told about it.</summary>
internal enum PublicationOutcome
{
    /// <summary>First on purpose. The files do not show which state is valid, so no outcome may be named.</summary>
    Unknown,
    NotPublished,

    /// <summary>The rename reported a failure, but the files prove the new state.</summary>
    PublishedAfterFailure,
    Published,
}
