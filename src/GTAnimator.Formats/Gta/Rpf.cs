using System.IO.Compression;
using System.Text;

namespace GTAnimator.Formats.Gta;

/// <summary>A resource file (ycd, yft, ...) lying in one of the .rpf archives on disk.</summary>
internal sealed record RpfResource(string Archive, long Offset, uint Size, string Name, string Folder, uint SystemFlags)
{
    public Resource Open() => new(Read(), Resource.PagesSize(SystemFlags));

    /// <summary>Returns the unpacked resource section (without the 16 byte header).</summary>
    public byte[] Read()
    {
        using var file = File.OpenRead(Archive);
        file.Position = Offset + 16;
        var packed = new byte[Size - 16];
        file.ReadExactly(packed);
        return Rpf.Inflate(packed);
    }
}

/// <summary>Table of contents of RPF7 archives, including nested ones.</summary>
internal static class Rpf
{
    private const uint Magic = 0x52504637, Open = 0x4E45504F, Aes = 0x0FFFFFF9, Directory = 0x7FFFFF00;

    public static byte[] Inflate(byte[] data)
    {
        using var result = new MemoryStream();
        using (var deflate = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress))
            deflate.CopyTo(result);
        return result.ToArray();
    }

    public static void Scan(string path, Keys keys, Action<RpfResource> found)
    {
        using var file = File.OpenRead(path);
        Scan(new BinaryReader(file), path, 0, file.Length, Path.GetFileName(path), Path.GetFileName(path), keys, found);
    }

    private static void Scan(BinaryReader reader, string archive, long start, long size, string name, string folder, Keys keys,
        Action<RpfResource> found)
    {
        reader.BaseStream.Position = start;
        if (reader.ReadUInt32() != Magic) return;
        var count = reader.ReadInt32();
        var namesLength = reader.ReadInt32();
        var encryption = reader.ReadUInt32();
        var entries = reader.ReadBytes(count * 16);
        var names = reader.ReadBytes(namesLength);

        if (encryption == Aes)
        {
            entries = keys.DecryptAes(entries);
            names = keys.DecryptAes(names);
        }
        else if (encryption is not (0 or Open))
        {
            entries = keys.DecryptNg(entries, name, (uint)size);
            names = keys.DecryptNg(names, name, (uint)size);
        }

        var nested = new List<(long Start, long Size, string Name, string Folder)>();
        // Directories precede their contents in the table, so paths can be built in one pass.
        var folders = new string[count];
        Array.Fill(folders, folder);
        for (var i = 0; i < count; i++)
        {
            var e = entries.AsSpan(i * 16, 16);
            var second = BitConverter.ToUInt32(e[4..]);
            var nameOffset = BitConverter.ToUInt16(e);
            var end = Array.IndexOf(names, (byte)0, nameOffset);
            var entryName = Encoding.ASCII.GetString(names, nameOffset, (end < 0 ? names.Length : end) - nameOffset);
            if (second == Directory)
            {
                int first = BitConverter.ToInt32(e[8..]), children = BitConverter.ToInt32(e[12..]);
                var path = i == 0 ? folder : folders[i] + "/" + entryName;
                for (var c = first; c < Math.Min(first + children, count); c++) folders[c] = path;
                continue;
            }
            var fileSize = (uint)(e[2] | e[3] << 8 | e[4] << 16);
            var offset = start + 512L * ((e[5] | e[6] << 8 | e[7] << 16) & 0x7FFFFF);

            if ((second & 0x80000000) == 0) // binary file; only archives inside archives matter here
            {
                if (entryName.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase))
                    nested.Add((offset, fileSize != 0 ? fileSize : BitConverter.ToUInt32(e[8..]), entryName, folders[i] + "/" + entryName));
                continue;
            }

            if (fileSize == 0xFFFFFF) // large files have their real size stored in their own header
            {
                reader.BaseStream.Position = offset;
                var h = reader.ReadBytes(16);
                fileSize = (uint)(h[7] | h[14] << 8 | h[5] << 16 | h[2] << 24);
            }
            if (fileSize > 16) found(new RpfResource(archive, offset, fileSize, entryName, folders[i], BitConverter.ToUInt32(e[8..])));
        }

        foreach (var child in nested)
            Scan(reader, archive, child.Start, child.Size, child.Name, child.Folder, keys, found);
    }
}
