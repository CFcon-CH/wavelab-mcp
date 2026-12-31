using System.Buffers.Binary;
using System.Text;

namespace WaveLab.Mcp.App.Tests.Icons;

/// <summary>Files made here byte by byte. None of them comes from another program.</summary>
internal static class IconFixtures
{
    public static readonly byte[] SmallImage = [1, 2, 3];
    public static readonly byte[] LargeImage = [4, 5, 6, 7, 8];
    private const int SectionAddress = 0x1000;
    private const int SectionFile = 0x200;

    /// <summary>A program with nothing but two images and, if wanted, the group that names them.</summary>
    public static byte[] Program(bool withGroup)
    {
        byte[] resources = Resources(withGroup ? 14 : 15);
        byte[] file = new byte[SectionFile + resources.Length];
        "MZ"u8.CopyTo(file);
        Int32(file, 0x3C, 0x80);
        "PE\0\0"u8.CopyTo(file.AsSpan(0x80));
        const int Header = 0x84;
        UInt16(file, Header, 0x8664);
        UInt16(file, Header + 2, 1);
        UInt16(file, Header + 16, 240);
        UInt16(file, Header + 18, 0x22);
        const int Optional = Header + 20;
        UInt16(file, Optional, 0x20B);
        Int32(file, Optional + 32, SectionAddress);
        Int32(file, Optional + 36, SectionFile);
        Int32(file, Optional + 56, 2 * SectionAddress);
        Int32(file, Optional + 60, SectionFile);
        Int32(file, Optional + 108, 16);
        Int32(file, Optional + 128, SectionAddress);
        Int32(file, Optional + 132, resources.Length);
        const int Section = Optional + 240;
        ".rsrc"u8.CopyTo(file.AsSpan(Section));
        Int32(file, Section + 8, resources.Length);
        Int32(file, Section + 12, SectionAddress);
        Int32(file, Section + 16, resources.Length);
        Int32(file, Section + 20, SectionFile);
        resources.CopyTo(file, SectionFile);
        return file;
    }

    /// <summary>What the two images look like as an .ico file.</summary>
    public static byte[] ExpectedIcon() =>
    [
        0, 0, 1, 0, 2, 0,
        16, 16, 0, 0, 1, 0, 32, 0, 3, 0, 0, 0, 38, 0, 0, 0,
        32, 32, 0, 0, 1, 0, 32, 0, 5, 0, 0, 0, 41, 0, 0, 0,
        .. SmallImage, .. LargeImage,
    ];

    public static byte[] Png(int size)
    {
        byte[] image = new byte[size];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(image, 0);
        return image;
    }

    public static byte[] MacIcon(params byte[][] images)
    {
        var file = new MemoryStream();
        Chunk("icns", 8 + images.Sum(image => image.Length + 8), []);
        foreach (byte[] image in images)
            Chunk("ic07", image.Length + 8, image);
        return file.ToArray();

        void Chunk(string type, int length, byte[] content)
        {
            byte[] size = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(size, length);
            file.Write([.. Encoding.ASCII.GetBytes(type), .. size, .. content]);
        }
    }

    private static byte[] Resources(int groupType)
    {
        byte[] group =
        [
            0, 0, 1, 0, 2, 0,
            16, 16, 0, 0, 1, 0, 32, 0, 3, 0, 0, 0, 1, 0,
            32, 32, 0, 0, 1, 0, 32, 0, 5, 0, 0, 0, 2, 0,
        ];
        byte[] table = new byte[208];
        Directory(table, 0, (3, 32, true), (groupType, 64, true));
        Directory(table, 32, (1, 88, true), (2, 112, true));
        Directory(table, 64, (1, 136, true));
        Directory(table, 88, (1033, 160, false));
        Directory(table, 112, (1033, 176, false));
        Directory(table, 136, (1033, 192, false));
        int position = table.Length;
        foreach (var (entry, content) in new[] { (160, SmallImage), (176, LargeImage), (192, group) })
        {
            Int32(table, entry, SectionAddress + position);
            Int32(table, entry + 4, content.Length);
            position += content.Length;
        }
        return [.. table, .. SmallImage, .. LargeImage, .. group];
    }

    private static void Directory(byte[] table, int at, params (int Id, int Target, bool IsDirectory)[] entries)
    {
        UInt16(table, at + 14, (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            Int32(table, at + 16 + 8 * i, entries[i].Id);
            Int32(table, at + 20 + 8 * i, entries[i].Target | (entries[i].IsDirectory ? int.MinValue : 0));
        }
    }

    private static void Int32(byte[] file, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);

    private static void UInt16(byte[] file, int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), value);
}
