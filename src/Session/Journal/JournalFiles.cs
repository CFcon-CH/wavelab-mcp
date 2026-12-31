using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Journal;

/// <summary>Reads the stored entries. There is no repair: whatever is not completely valid stays invalid.</summary>
internal static class JournalFiles
{
    /// <summary>Null if there is no valid proof of a setup for this target version.</summary>
    public static SetupRecord? ReadProof(SessionFolders folders)
    {
        try
        {
            var state = new JournalState();
            return state.TryRead(File.ReadAllBytes(folders.ProofFile), published: false) && state.Setup!.Target == folders.TargetVersion
                ? state.Setup : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Follows the common numbering of appended lines and published files. False for a gap, a leftover or damage.
    /// <paramref name="state"/> then holds the valid entries before it.
    /// </summary>
    public static bool Replay(JournalState state, ReadOnlySpan<byte> appended, SessionFolders folders)
    {
        var published = Directory.GetFileSystemEntries(folders.Published).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        published.Remove(SessionFolders.PublishTempName);
        while (true)
        {
            bool isPublished = published.Remove(SessionFolders.PublicationName(state.NextSeq));
            if (!isPublished && appended.IsEmpty)
                return published.Count == 0;
            var line = isPublished ? File.ReadAllBytes(folders.PublicationFile(state.NextSeq)) : FirstLine(appended);
            if (!state.TryRead(line, isPublished))
                return false;
            if (!isPublished)
                appended = appended[line.Length..];
        }
    }

    /// <summary>Up to and including the line feed. Without one the rest is an incomplete line.</summary>
    private static ReadOnlySpan<byte> FirstLine(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)'\n');
        return end < 0 ? bytes : bytes[..(end + 1)];
    }
}
