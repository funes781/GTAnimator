using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace GTAnimator.Automation;

/// <summary>Writes 8-bit RGB PNG images from 0xRRGGBB pixels.</summary>
internal static class Png
{
    public static byte[] Encode(uint[] pixels, int width, int height)
    {
        var raw = new byte[height * (width * 3 + 1)];
        var at = 0;
        for (var y = 0; y < height; y++)
        {
            raw[at++] = 0; // no filter on this row
            for (var x = 0; x < width; x++)
            {
                var color = pixels[y * width + x];
                raw[at++] = (byte)(color >> 16);
                raw[at++] = (byte)(color >> 8);
                raw[at++] = (byte)color;
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 2); // 8 bits, RGB

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);

        using var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", []);
        return file.ToArray();
    }

    private static void Chunk(Stream file, string type, byte[] data)
    {
        var name = Encoding.ASCII.GetBytes(type);
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        file.Write(number);
        file.Write(name);
        file.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(0xFFFFFFFF, name), data));
        file.Write(number);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }
}
