using System.Buffers.Binary;

namespace WaveLab.Mcp.App.Icons;

/// <summary>Reads the largest PNG image of an .icns file. Older image formats in the file are ignored.</summary>
internal static class MacIconFile
{
    private const int ChunkHeader = 8;

    private static ReadOnlySpan<byte> FileMark => "icns"u8;

    private static ReadOnlySpan<byte> PngMark => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // The name of the bundle is assumed from the Windows installation and has not been checked on a Mac.
    public static byte[]? ReadInstalled() => ReadFolder("/Applications/WaveLab 13.app/Contents/Resources");

    /// <summary>Null if the folder is missing or its first .icns file has no complete PNG image.</summary>
    public static byte[]? ReadFolder(string resources)
    {
        try
        {
            string path = Directory.EnumerateFiles(resources, "*.icns").Order(StringComparer.Ordinal).First();
            return LargestPng(File.ReadAllBytes(path));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? LargestPng(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith(FileMark))
            return null;
        ReadOnlySpan<byte> largest = [];
        var rest = file[ChunkHeader..];
        while (!rest.IsEmpty)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(rest[4..]);
            var image = rest[ChunkHeader..length];
            if (image.StartsWith(PngMark) && image.Length > largest.Length)
                largest = image;
            rest = rest[length..];
        }
        return largest.IsEmpty ? null : largest.ToArray();
    }
}
