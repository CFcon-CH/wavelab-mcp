using System.Buffers.Binary;
using System.Reflection.PortableExecutable;

namespace WaveLab.Mcp.App.Icons;

/// <summary>Reads the first icon group of a program file and returns it as the content of an .ico file. The program is not run.</summary>
internal static class WindowsIconFile
{
    private const uint IconType = 3;
    private const uint GroupType = 14;
    private const int GroupHeader = 6;
    private const int GroupEntry = 14;
    private const int FileEntry = 16;

    public static byte[]? ReadInstalled() => Read(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steinberg", "WaveLab 13", "WaveLab13.exe"));

    /// <summary>Null if the file is missing or has no complete icon.</summary>
    public static byte[]? Read(string path)
    {
        try
        {
            using var program = new PEReader(File.OpenRead(path));
            return Build(program);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[] Build(PEReader program)
    {
        var table = program.GetSectionData(program.PEHeaders.PEHeader!.ResourceTableDirectory.RelativeVirtualAddress).GetContent().AsSpan();
        var group = Resource(program, table, GroupType, null);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(group[4..]);
        byte[] header = new byte[GroupHeader + FileEntry * count];
        group[..GroupHeader].CopyTo(header);
        var images = new MemoryStream();
        for (int i = 0; i < count; i++)
        {
            var source = group.Slice(GroupHeader + GroupEntry * i, GroupEntry);
            var target = header.AsSpan(GroupHeader + FileEntry * i, FileEntry);
            // Both entries are equal up to the last field: a resource number there, the position in the file here.
            source[..12].CopyTo(target);
            BinaryPrimitives.WriteInt32LittleEndian(target[12..], header.Length + (int)images.Length);
            images.Write(Resource(program, table, IconType, BinaryPrimitives.ReadUInt16LittleEndian(source[12..])));
        }
        return [.. header, .. images.ToArray()];
    }

    /// <summary>Type, name and language are three levels of the same table. The first language is as good as any other.</summary>
    private static ReadOnlySpan<byte> Resource(PEReader program, ReadOnlySpan<byte> table, uint type, uint? name)
    {
        int entry = Child(table, Child(table, Child(table, 0, type), name), null);
        int address = BinaryPrimitives.ReadInt32LittleEndian(table[entry..]);
        int size = BinaryPrimitives.ReadInt32LittleEndian(table[(entry + 4)..]);
        return program.GetSectionData(address).GetContent(0, size).AsSpan();
    }

    /// <param name="table">The whole resource table.</param>
    /// <param name="level">Where the level starts.</param>
    /// <param name="id">Null: the first entry.</param>
    private static int Child(ReadOnlySpan<byte> table, int level, uint? id)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(table[(level + 12)..]) + BinaryPrimitives.ReadUInt16LittleEndian(table[(level + 14)..]);
        for (int i = 0; i < count; i++)
        {
            var entry = table.Slice(level + 16 + 8 * i, 8);
            if (id is null || BinaryPrimitives.ReadUInt32LittleEndian(entry) == id)
                return BinaryPrimitives.ReadInt32LittleEndian(entry[4..]) & int.MaxValue;
        }
        throw new BadImageFormatException("The program has no such resource.");
    }
}
