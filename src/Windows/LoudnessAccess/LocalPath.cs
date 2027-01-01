using System.Buffers;

namespace WaveLab.Mcp.Windows.LoudnessAccess;

/// <summary>A path split into a drive and plain names, checked without any file access.</summary>
internal sealed record LocalPath(string Drive, string[] Names)
{
    private const int LongestName = 255;

    // The colon would open a data stream, the others are wildcards or never part of a name.
    private static readonly SearchValues<char> Forbidden =
        SearchValues.Create([':', '*', '?', '"', '<', '>', '|', .. Enumerable.Range(0, 32).Select(code => (char)code)]);

    /// <summary>
    /// Null for everything but a drive letter followed by at least one plain name. That refuses network and device paths, relative
    /// paths, a whole drive, "..", data streams, wildcards and every spelling Windows would quietly change.
    /// </summary>
    public static LocalPath? Parse(string path)
    {
        string[] parts = path.Replace('/', '\\').Split('\\');
        string[] names = parts[1..];
        bool valid = parts[0].Length == 2 && char.IsAsciiLetter(parts[0][0]) && parts[0][1] == ':' && names.Length > 0
            && Array.TrueForAll(names, IsPlain);
        return valid ? new LocalPath(parts[0].ToUpperInvariant(), names) : null;
    }

    /// <summary>The names from the folder down to this path. Null if this path is not inside, which includes the folder itself.</summary>
    public string[]? Below(LocalPath folder)
    {
        bool inside = Drive == folder.Drive && Names.Length > folder.Names.Length
            && Names.Take(folder.Names.Length).SequenceEqual(folder.Names, StringComparer.OrdinalIgnoreCase);
        return inside ? Names[folder.Names.Length..] : null;
    }

    /// <summary>A name that ends in a dot or a space covers "." and ".." too.</summary>
    private static bool IsPlain(string name) => name.Length is > 0 and <= LongestName && name[^1] is not ('.' or ' ')
        && !name.AsSpan().ContainsAny(Forbidden);
}
