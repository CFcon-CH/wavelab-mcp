using System.Buffers.Binary;
using System.Text;
using WaveLab.Mcp.Carrier.Riff;
using WaveLab.Mcp.Contracts.Errors;
using static WaveLab.Mcp.Carrier.Tests.Fixtures.CarrierFixtures;

namespace WaveLab.Mcp.Carrier.Tests.Riff;

public sealed class RiffReaderTests
{
    [Theory]
    [InlineData("|Id=007")]
    [InlineData("|Id=007\0")]
    [InlineData("|Id=007\0\0")]
    public void ReadsTheExactCommentAndPreservesTheMarkerDigits(string ending)
    {
        // The observed profile can count a pad byte in the length of an otherwise odd, NUL-terminated note.
        var json = Encoding.UTF8.GetBytes(Accepted + (Accepted.Length % 2 == 0 ? "" : " "));
        var wave = Wave(Note(json, ending));
        Assert.Null(RiffReader.Read(wave, out var marker));
        Assert.Equal(json, marker.Json.ToArray());
        Assert.Equal("007", marker.Id);
    }

    [Fact]
    public void FindsTheTargetThroughCueIdsRatherThanOrderOrOtherChunks()
    {
        var json = Encoding.UTF8.GetBytes(Accepted);
        var wave = BuildRiff(Chunk("JUNK", [1]), Chunk("fmt ", Format()), Chunk("data", new byte[4]),
            Chunk("r64m", json), Chunk("cue ", Cues(2, 19)),
            List(Note("{}"u8.ToArray(), id: 2), LabelChunk(19), LabelChunk(2, "Other"), Note(json)));
        Assert.Null(RiffReader.Read(wave, out var marker));
        Assert.Equal(json, marker.Json.ToArray());
    }

    [Theory]
    [InlineData("|Id=")]
    [InlineData("|Id=-1")]
    [InlineData("|ID=007")]
    [InlineData("|Id=007 ")]
    [InlineData("|Id=007\0\0\0")]
    [InlineData("|Id=٠٠٧")]
    public void RejectsUnsupportedCommentEndings(string ending) => Invalid(Wave(Note("{}"u8.ToArray(), ending)));

    [Fact]
    public void RejectsDoubleNullOfTheWrongParity() => Invalid(Wave(Note("{} "u8.ToArray(), "|Id=007\0\0")));

    [Fact]
    public void RejectsMetadataThatDoesNotIdentifyExactlyOneResponse()
    {
        var note = Note("{}"u8.ToArray());
        Check(Cues(19), List(LabelChunk(19, "other"), note));
        Check(Cues(19), List(LabelChunk(19), Note("{}"u8.ToArray(), id: 20)));
        Check(Cues(20), List(LabelChunk(19), note));
        Check(Cues(19), List(LabelChunk(19), note, note));
        Check(Cues(19), List(LabelChunk(19), LabelChunk(19), note));
        Check(Cues(19, 19), List(LabelChunk(19), note));
        Check(Cues(2, 19), List(LabelChunk(19), LabelChunk(2), note, Note("{}"u8.ToArray(), id: 2)));
        Check(Cues(19), List(LabelChunk(19)));
        Check(Cues(19), List(note));
        Check(Cues(19, 2), List(LabelChunk(19), note, Note("{}"u8.ToArray(), id: 2)));
        Check(Cues(), List(LabelChunk(19), note));
        Check(Cues(19), List(Chunk("labl", [1]), note));
        Check(Cues(19), List(LabelChunk(19), Chunk("note", [1, 2, 3])));
        Check(Cues(19), List(LabelChunk(19), Chunk("note", Tagged(19, "type=1|comment={}|Id=5"u8.ToArray()))));
        Check(Cues(19), List(LabelChunk(19, Label + "\0X"), note));
        Check(Cues(19), Chunk("LIST", "INFO"u8.ToArray()));
        Check(Cues(19), List());
        Check(Cues(19), List(LabelChunk(19), Chunk("ltxt", [1, 2, 3, 4])));

        static void Check(byte[] cues, byte[] list) =>
            Invalid(BuildRiff(Chunk("fmt ", Format()), Chunk("data", new byte[4]), Chunk("cue ", cues), list));
    }

    [Fact]
    public void RejectsATruncatedSubchunkHeaderAfterAValidMarker()
    {
        var marker = Note("{}"u8.ToArray());
        Assert.Null(RiffReader.Read(Wave(marker), out _));
        Invalid(BuildRiff(Chunk("fmt ", Format()), Chunk("data", new byte[4]), Chunk("cue ", Cues(19)),
            List(LabelChunk(19), marker, "JUNK"u8.ToArray())));
    }

    [Fact]
    public void RejectsAnUnsupportedSubchunkEvenWhenItsCueIdIsKnown()
    {
        var marker = Note("{}"u8.ToArray());
        Assert.Null(RiffReader.Read(Wave(marker), out _));
        Invalid(BuildRiff(Chunk("fmt ", Format()), Chunk("data", new byte[4]), Chunk("cue ", Cues(19)),
            List(LabelChunk(19), marker, Chunk("ltxt", Tagged(19, new byte[16])))));
    }

    [Fact]
    public void RejectsLengthPaddingAndFormatMismatches()
    {
        var good = Wave(Note("{}"u8.ToArray()));
        for (var size = 0; size < good.Length; ++size)
            Invalid(good.AsSpan(0, size));
        Invalid([.. good, 0]);
        var copy = (byte[])good.Clone();
        copy[8] = (byte)'X';
        Invalid(copy);
        copy = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(16), uint.MaxValue);
        Invalid(copy);
        copy = (byte[])good.Clone();
        copy[^1] = 2;
        Invalid(copy);

        var list = List(LabelChunk(19), Note("{}"u8.ToArray()));
        var fmt = Chunk("fmt ", Format());
        var cue = Chunk("cue ", Cues(19));
        var data = Chunk("data", new byte[4]);
        Invalid(BuildRiff(Chunk("fmt ", Format(44100)), data, cue, list));
        Invalid(BuildRiff(Chunk("fmt ", [.. Format(), 0, 0]), data, cue, list));
        Invalid(BuildRiff(fmt, Chunk("data", [0, 0, 0]), cue, list));
        Invalid(BuildRiff(fmt, Chunk("data", []), cue, list));
        Invalid(BuildRiff(fmt, Chunk("data", new byte[2]), cue, list));
        Invalid(BuildRiff(fmt, data, cue, list, fmt));
        Invalid(BuildRiff(fmt, data, cue, list, data));
        Invalid(BuildRiff(fmt, data, cue, list, cue));
        Invalid(BuildRiff(fmt, data, cue, list, list));
        Invalid(BuildRiff(data, cue, list));
        Invalid(BuildRiff(fmt, cue, list));
        Invalid(BuildRiff(fmt, data, list));
        Invalid(BuildRiff(fmt, data, cue));
        Invalid(BuildRiff(fmt, data, cue, list, Chunk("fact", [])));

        var badCue = Cues(19);
        badCue[12] = (byte)'x';
        Invalid(BuildRiff(fmt, data, Chunk("cue ", badCue), list));
        badCue = Cues(19);
        badCue[16] = 1;
        Invalid(BuildRiff(fmt, data, Chunk("cue ", badCue), list));
        badCue = Cues(19);
        badCue[20] = 1;
        Invalid(BuildRiff(fmt, data, Chunk("cue ", badCue), list));
        badCue = Cues(19);
        badCue[8] = 0;
        Invalid(BuildRiff(fmt, data, Chunk("cue ", badCue), list));
        Invalid(BuildRiff(fmt, data, Chunk("cue ", [2, 0]), list));
        Invalid(BuildRiff(fmt, data, Chunk("cue ", Cues(19)[..^1]), list));
        var badPadding = Chunk("JUNK", [3]);
        badPadding[^1] = 2;
        Invalid(BuildRiff(fmt, data, cue, list, badPadding));
        Invalid(BuildRiff(fmt, data, cue, list, Chunk("JUNK", [3])[..^1]).AsSpan()[..^1]);
        Invalid(BuildRiff(fmt, data, cue, list, [1, 2]));
    }

    [Fact]
    public void DeterministicCorpusNeverAcceptsAnIndependentlyInvalidFile()
    {
        var random = new Random(19481);
        var good = Wave(Note(Encoding.UTF8.GetBytes(Accepted)));
        var malformed = new byte[good.Length];
        for (var i = 0; i < 100000; ++i)
        {
            if (i % 4 == 0)
            {
                random.NextBytes(malformed);
                malformed[0] = 0; // Cannot be RIFF, regardless of the other bytes.
            }
            else
            {
                good.CopyTo(malformed, 0);
                int offset = (i % 4) switch
                {
                    1 => 4,  // RIFF length; physical length is unchanged.
                    2 => 24, // PCM sample rate; the only qualified rate is 48 kHz.
                    _ => 60, // Cue ID; associated list entries still reference the original ID.
                };
                malformed[offset + random.Next(4)] ^= (byte)random.Next(1, 256);
            }
            Invalid(malformed);
        }
    }

    private static void Invalid(ReadOnlySpan<byte> bytes)
    {
        Assert.Equal(ErrorCode.ResponseInvalid, RiffReader.Read(bytes, out var marker));
        Assert.True(marker.Json.IsEmpty);
        Assert.Null(marker.Id);
    }
}
