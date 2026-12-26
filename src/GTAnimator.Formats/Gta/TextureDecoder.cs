using GTAnimator.Core;

namespace GTAnimator.Formats.Gta;

/// <summary>Turns the pixel formats of the game's textures (and of .dds files) into plain pixels.</summary>
internal static class TextureDecoder
{
    // Direct3D format codes, as textures store them.
    private const uint Argb = 21, Xrgb = 22, A1Rgb5 = 25, Alpha = 28, Abgr = 32, Luminance = 50;
    private const uint Dxt1 = 0x31545844, Dxt3 = 0x33545844, Dxt5 = 0x35545844, Ati1 = 0x31495441, Ati2 = 0x32495441;

    /// <summary>Larger textures are read from a smaller mip; the view does not need more.</summary>
    private const int LargestSide = 512;

    /// <summary>Reads pixels stored mip after mip from <paramref name="at"/>; null for an unknown format or cut data.</summary>
    public static Texture? Decode(byte[] data, int at, int width, int height, uint format, int mips)
    {
        var block = format switch { Dxt1 or Ati1 => 8, Dxt3 or Dxt5 or Ati2 => 16, _ => 0 };
        var bytes = format switch { Argb or Xrgb or Abgr => 4, A1Rgb5 => 2, Alpha or Luminance => 1, _ => 0 };
        if (width <= 0 || height <= 0 || at < 0 || block == 0 && bytes == 0) return null;

        long Size() => block > 0 ? (long)((width + 3) / 4) * ((height + 3) / 4) * block : (long)width * height * bytes;

        for (var mip = 1; mip < mips && Math.Max(width, height) > LargestSide; mip++)
        {
            at = (int)Math.Min(int.MaxValue, at + Size());
            (width, height) = (Math.Max(1, width / 2), Math.Max(1, height / 2));
        }
        if (at + Size() > data.Length || Math.Max(width, height) > 8192) return null;

        var pixels = new uint[width * height];
        if (block > 0) Blocks(data, at, width, height, format, pixels);
        else
            for (var i = 0; i < pixels.Length; i++)
            {
                var p = at + i * bytes;
                pixels[i] = format switch
                {
                    Argb => BitConverter.ToUInt32(data, p),
                    Xrgb => BitConverter.ToUInt32(data, p) | 0xFF000000,
                    Abgr => Color(data[p], data[p + 1], data[p + 2], data[p + 3]),
                    A1Rgb5 => Color5(BitConverter.ToUInt16(data, p)),
                    Luminance => Color(data[p], data[p], data[p], 255),
                    _ => Color(255, 255, 255, data[p]),
                };
            }
        return new Texture(width, height, pixels);
    }

    /// <summary>A .dds file, as XML exports keep textures next to the model.</summary>
    public static Texture? Dds(byte[] file)
    {
        if (file.Length < 128 || BitConverter.ToUInt32(file) != 0x20534444) return null;
        int height = BitConverter.ToInt32(file, 12), width = BitConverter.ToInt32(file, 16);
        var mips = Math.Max(1, BitConverter.ToInt32(file, 28));
        var flags = BitConverter.ToUInt32(file, 80);
        var format = (flags & 0x4) != 0 ? BitConverter.ToUInt32(file, 84)
            : BitConverter.ToInt32(file, 88) switch
            {
                32 => BitConverter.ToUInt32(file, 92) == 0x00FF0000 ? Argb : Abgr,
                16 => A1Rgb5,
                8 => (flags & 0x2) != 0 ? Alpha : Luminance,
                _ => 0u,
            };
        return Decode(file, 128, width, height, format, mips);
    }

    private static uint Color(int red, int green, int blue, int alpha) =>
        (uint)alpha << 24 | (uint)red << 16 | (uint)green << 8 | (uint)blue;

    private static uint Color5(ushort value)
    {
        int Five(int shift) => (value >> shift & 31) * 255 / 31;
        return Color(Five(10), Five(5), Five(0), (value & 0x8000) != 0 ? 255 : 0);
    }

    /// <summary>The block compressed formats: every 4 x 4 pixels share two end values.</summary>
    private static void Blocks(byte[] data, int at, int width, int height, uint format, uint[] pixels)
    {
        Span<uint> colors = stackalloc uint[16];
        Span<byte> first = stackalloc byte[16], second = stackalloc byte[16];
        for (var top = 0; top < height; top += 4)
        for (var left = 0; left < width; left += 4)
        {
            switch (format)
            {
                case Dxt1:
                    ColorBlock(data, at, colors, true);
                    at += 8;
                    break;
                case Dxt3:
                    ColorBlock(data, at + 8, colors, false);
                    for (var i = 0; i < 16; i++)
                        colors[i] = colors[i] & 0xFFFFFF | (uint)((data[at + i / 2] >> i % 2 * 4 & 15) * 17) << 24;
                    at += 16;
                    break;
                case Dxt5:
                    ColorBlock(data, at + 8, colors, false);
                    Ramp(data, at, first);
                    for (var i = 0; i < 16; i++) colors[i] = colors[i] & 0xFFFFFF | (uint)first[i] << 24;
                    at += 16;
                    break;
                case Ati1:
                    Ramp(data, at, first);
                    for (var i = 0; i < 16; i++) colors[i] = Color(first[i], first[i], first[i], 255);
                    at += 8;
                    break;
                default: // ATI2: two channels, the third one is left full
                    Ramp(data, at, first);
                    Ramp(data, at + 8, second);
                    for (var i = 0; i < 16; i++) colors[i] = Color(second[i], first[i], 255, 255);
                    at += 16;
                    break;
            }
            for (var i = 0; i < 16; i++)
            {
                int x = left + i % 4, y = top + i / 4;
                if (x < width && y < height) pixels[y * width + x] = colors[i];
            }
        }
    }

    /// <summary>Two RGB565 colors and two bits per pixel choosing between them and their mixes.</summary>
    private static void ColorBlock(byte[] data, int at, Span<uint> pixels, bool punchThrough)
    {
        ushort a = BitConverter.ToUInt16(data, at), b = BitConverter.ToUInt16(data, at + 2);
        static (int R, int G, int B) Split(ushort c) => ((c >> 11) * 255 / 31, (c >> 5 & 63) * 255 / 63, (c & 31) * 255 / 31);
        var (r0, g0, b0) = Split(a);
        var (r1, g1, b1) = Split(b);
        Span<uint> palette = stackalloc uint[4];
        palette[0] = Color(r0, g0, b0, 255);
        palette[1] = Color(r1, g1, b1, 255);
        if (a > b || !punchThrough)
        {
            palette[2] = Color((2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3, 255);
            palette[3] = Color((r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3, 255);
        }
        else
        {
            palette[2] = Color((r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2, 255);
            palette[3] = 0; // a hole
        }
        var bits = BitConverter.ToUInt32(data, at + 4);
        for (var i = 0; i < 16; i++) pixels[i] = palette[(int)(bits >> i * 2 & 3)];
    }

    /// <summary>Two values and three bits per pixel choosing a step between them (DXT5 alpha, ATI1, ATI2).</summary>
    private static void Ramp(byte[] data, int at, Span<byte> pixels)
    {
        int a = data[at], b = data[at + 1];
        Span<byte> values = stackalloc byte[8];
        (values[0], values[1]) = ((byte)a, (byte)b);
        var steps = a > b ? 7 : 5;
        for (var i = 1; i < steps; i++) values[i + 1] = (byte)(((steps - i) * a + i * b) / steps);
        if (a <= b) (values[6], values[7]) = (0, 255);
        var bits = BitConverter.ToUInt64(data, at) >> 16;
        for (var i = 0; i < 16; i++) pixels[i] = values[(int)(bits >> i * 3 & 7)];
    }
}
