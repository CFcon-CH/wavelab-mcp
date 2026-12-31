using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WaveLab.Mcp.Session.Journal;

/// <summary>
/// One line: SHA-256 in lower case, a space, a JSON object and a line feed. The hash covers the previous hash and the
/// JSON bytes. It detects damage, not forgery and not an older copy.
/// </summary>
internal static class JournalLine
{
    public const int MaxLength = 4096;
    private const int HashLength = 64;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    /// <summary>What the first line continues.</summary>
    public static byte[] InitialHash => new byte[SHA256.HashSizeInBytes];

    public static byte[] Format(JournalRecord entry, byte[] previousHash)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(entry, Json);
        string hash = Convert.ToHexStringLower(SHA256.HashData([.. previousHash, .. json]));
        return [.. Encoding.ASCII.GetBytes(hash), (byte)' ', .. json, (byte)'\n'];
    }

    public static byte[] HashOf(ReadOnlySpan<byte> line) => Convert.FromHexString(Encoding.ASCII.GetString(line[..HashLength]));

    /// <summary>
    /// Null for anything but the exact bytes <see cref="Format"/> would write. That covers the hash, unknown, missing and
    /// repeated fields, other spellings and incomplete lines.
    /// </summary>
    public static JournalRecord? Parse(ReadOnlySpan<byte> line, byte[] previousHash)
    {
        if (line.Length is <= HashLength + 2 or > MaxLength)
            return null;
        try
        {
            var entry = JsonSerializer.Deserialize<JournalRecord>(line[(HashLength + 1)..^1], Json);
            return entry is not null && line.SequenceEqual(Format(entry, previousHash)) ? entry : null;
        }
        catch (Exception)
        {
            // JsonException or, for a missing or unknown type, NotSupportedException. Neither is an entry.
            return null;
        }
    }
}
