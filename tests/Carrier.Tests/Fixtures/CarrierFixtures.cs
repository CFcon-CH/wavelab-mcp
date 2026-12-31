using System.Text;

namespace WaveLab.Mcp.Carrier.Tests.Fixtures;

internal static class CarrierFixtures
{
    internal const string Label = "JSON_PROBE_COMMENT";
    internal const string RequestId = "00112233-4455-6677-8899-aabbccddeeff";
    internal const string Accepted = "{\"schema_version\":1,\"request_id\":\"" + RequestId +
        "\",\"session_generation\":2,\"operation\":\"carrier_selftest\",\"phase\":\"execution\",\"ok\":true,\"payload\":{}}";

    internal static byte[] Chunk(string tag, byte[] bytes) => Pack(writer =>
    {
        writer.Write(Encoding.ASCII.GetBytes(tag));
        writer.Write(bytes.Length);
        writer.Write(bytes);
        if (bytes.Length % 2 != 0)
            writer.Write((byte)0);
    });

    internal static byte[] Tagged(int id, byte[] bytes) => Pack(writer =>
    {
        writer.Write(id);
        writer.Write(bytes);
    });

    internal static byte[] Format(int rate = 48000) => Pack(writer =>
    {
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
    });

    internal static byte[] Cues(params int[] ids) => Pack(writer =>
    {
        writer.Write(ids.Length);
        foreach (var id in ids)
        {
            writer.Write(id);
            writer.Write(1);
            writer.Write("data"u8);
            writer.Write(0L);
            writer.Write(1);
        }
    });

    internal static byte[] LabelChunk(int id, string label = Label) =>
        Chunk("labl", Tagged(id, Encoding.UTF8.GetBytes(label + "\0")));

    internal static byte[] Note(byte[] json, string ending = "|Id=007", int id = 19) =>
        Chunk("note", Tagged(id, [.. "type=0|comment="u8, .. json, .. Encoding.UTF8.GetBytes(ending)]));

    internal static byte[] List(params byte[][] entries) => Chunk("LIST", Join("adtl"u8, entries));

    internal static byte[] BuildRiff(params byte[][] chunks) => Chunk("RIFF", Join("WAVE"u8, chunks));

    internal static byte[] Wave(byte[] note) => BuildRiff(Chunk("fmt ", Format()), Chunk("data", new byte[4]),
        Chunk("cue ", Cues(19)), List(LabelChunk(19), note));

    private static byte[] Join(ReadOnlySpan<byte> prefix, byte[][] parts)
    {
        using var stream = new MemoryStream();
        stream.Write(prefix);
        foreach (var part in parts)
            stream.Write(part);
        return stream.ToArray();
    }

    private static byte[] Pack(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        write(writer);
        return stream.ToArray();
    }
}
