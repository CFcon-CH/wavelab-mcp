using System.Buffers.Binary;
using System.Text;
using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Riff;

public static class RiffReader
{
    private const int HeaderSize = 8;
    private const int CuePointSize = 24;
    private const int SampleSize = 2;
    // The observed output preset: PCM, mono, 48 kHz, 16-bit, no fmt extension.
    private static ReadOnlySpan<byte> Format => [1, 0, 1, 0, 128, 187, 0, 0, 0, 119, 1, 0, 2, 0, 16, 0];

    /// <summary>Validates a complete snapshot, without claiming execution has ended or changes are safe.</summary>
    public static ErrorCode? ReadResponse(ReadOnlySpan<byte> file, ResponseContext expected, long received, long deadline,
        out CarrierEnvelope? response)
    {
        response = null;
        var failure = Read(file, out var marker);
        return failure ?? EnvelopeCodec.Read(marker.Json, expected, received, deadline, out response);
    }

    /// <summary>Reads framing only. Call EnvelopeCodec before trusting the JSON or its correlation.</summary>
    public static ErrorCode? Read(ReadOnlySpan<byte> file, out ResponseMarker marker)
    {
        marker = default;
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file[8..12].SequenceEqual("WAVE"u8)
            || U32(file[4..]) != file.Length - HeaderSize)
            return ErrorCode.ResponseInvalid;

        if (!ReadWave(file[12..], out var samples, out var cue, out var adtl)
            || !ReadCues(cue, samples, out var ids)
            || !FindNote(adtl, ids, out var note)
            || !ReadNote(note, out marker))
            return ErrorCode.ResponseInvalid;

        return null;
    }

    private static bool ReadWave(ReadOnlySpan<byte> chunks, out int samples, out ReadOnlySpan<byte> cue,
        out ReadOnlySpan<byte> adtl)
    {
        samples = 0;
        cue = default;
        adtl = default;
        if (!IndexWaveChunks(chunks, out var index)
            || !index.TryGetValue(U32("fmt "u8), out var fmt) || !chunks[fmt].SequenceEqual(Format)
            || !index.TryGetValue(U32("data"u8), out var data)
            || !index.TryGetValue(U32("cue "u8), out var cueRange)
            || !index.TryGetValue(U32("LIST"u8), out var listRange))
            return false;

        var dataLength = chunks[data].Length;
        var list = chunks[listRange];
        cue = chunks[cueRange];
        if (dataLength == 0 || dataLength % SampleSize != 0 || cue.Length < 4
            || !list.StartsWith("adtl"u8) || list.Length == 4)
            return false;

        samples = dataLength / SampleSize;
        adtl = list[4..];
        return true;
    }

    private static bool IndexWaveChunks(ReadOnlySpan<byte> chunks, out Dictionary<uint, Range> index)
    {
        index = new(4);
        for (var remaining = chunks; !remaining.IsEmpty;)
        {
            var offset = chunks.Length - remaining.Length;
            if (!TakeChunk(ref remaining, out var tag, out var body))
                return false;
            if (tag.SequenceEqual("JUNK"u8) || tag.SequenceEqual("r64m"u8))
                continue;
            var start = offset + HeaderSize;
            // Only the four required chunks can enter a successful snapshot. Ancillary bytes are never searched.
            if (index.Count == 4 || !index.TryAdd(U32(tag), start..(start + body.Length)))
                return false;
        }
        return true;
    }

    private static bool ReadCues(ReadOnlySpan<byte> body, int samples, out HashSet<uint> ids)
    {
        ids = [];
        var count = U32(body);
        if (count == 0 || 4UL + CuePointSize * (ulong)count != (ulong)body.Length)
            return false;

        for (var entries = body[4..]; !entries.IsEmpty; entries = entries[CuePointSize..])
        {
            var position = U32(entries[20..]);
            if (!entries[8..12].SequenceEqual("data"u8) || U32(entries[12..]) != 0 || U32(entries[16..]) != 0
                || position >= samples || U32(entries[4..]) != position || !ids.Add(U32(entries)))
                return false;
        }
        return true;
    }

    private static bool FindNote(ReadOnlySpan<byte> adtl, HashSet<uint> ids, out ReadOnlySpan<byte> note)
    {
        note = default;
        uint? target = null;
        var labels = new HashSet<uint>();
        var notes = new Dictionary<uint, Range>();
        for (var remaining = adtl; !remaining.IsEmpty;)
        {
            var offset = adtl.Length - remaining.Length;
            if (!TakeChunk(ref remaining, out var tag, out var body) || body.Length < 4)
                return false;
            var start = offset + HeaderSize;
            var id = U32(body);
            if (!ids.Contains(id))
                return false;
            if (tag.SequenceEqual("labl"u8))
            {
                if (!ReadLabel(body[4..], id, labels, ref target))
                    return false;
            }
            else if (!tag.SequenceEqual("note"u8) || !notes.TryAdd(id, (start + 4)..(start + body.Length)))
            {
                return false;
            }
        }
        if (target is not uint markerId || labels.Count != ids.Count || notes.Count != ids.Count)
            return false;
        note = adtl[notes[markerId]];
        return true;
    }

    private static bool ReadLabel(ReadOnlySpan<byte> text, uint id, HashSet<uint> labels, ref uint? target)
    {
        text = WithoutTerminator(text);
        if (!labels.Add(id) || text.Contains((byte)0))
            return false;
        if (!text.SequenceEqual("JSON_PROBE_COMMENT"u8))
            return true;
        if (target.HasValue)
            return false;
        target = id;
        return true;
    }

    private static bool ReadNote(ReadOnlySpan<byte> note, out ResponseMarker marker)
    {
        marker = default;
        note = WithoutTerminator(note);
        ReadOnlySpan<byte> prefix = "type=0|comment="u8;
        ReadOnlySpan<byte> separator = "|Id="u8;
        var end = note.LastIndexOf(separator);
        if (!note.StartsWith(prefix) || end <= prefix.Length)
            return false;
        var digits = note[(end + separator.Length)..];
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
            return false;
        marker = new(note[prefix.Length..end], Encoding.ASCII.GetString(digits));
        return true;
    }

    private static ReadOnlySpan<byte> WithoutTerminator(ReadOnlySpan<byte> text)
    {
        // Some WaveLab output chunks count the alignment NUL in the declared even length.
        if (text.Length % 2 == 0 && text.EndsWith("\0\0"u8))
            return text[..^2];
        return text.EndsWith("\0"u8) ? text[..^1] : text;
    }

    private static bool TakeChunk(scoped ref ReadOnlySpan<byte> chunks, out ReadOnlySpan<byte> tag, out ReadOnlySpan<byte> body)
    {
        tag = default;
        body = default;
        if (chunks.Length < HeaderSize)
            return false;
        var length = U32(chunks[4..]);
        var pad = length & 1;
        if ((ulong)length + pad > (ulong)(chunks.Length - HeaderSize))
            return false;
        var end = HeaderSize + (int)length;
        if (pad != 0 && chunks[end] != 0)
            return false;
        tag = chunks[..4];
        body = chunks[HeaderSize..end];
        chunks = chunks[(end + (int)pad)..];
        return true;
    }

    private static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);
}
