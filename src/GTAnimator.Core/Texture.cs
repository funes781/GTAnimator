namespace GTAnimator.Core;

/// <summary>A picture laid over a mesh. Pixels are 0xAARRGGBB, row by row from the top.</summary>
public sealed class Texture
{
    /// <summary>One size of the picture.</summary>
    public readonly record struct Level(int Width, int Height, uint[] Pixels);

    public Texture(int width, int height, uint[] pixels)
    {
        var levels = new List<Level> { new(width, height, pixels) };
        // Each next level is half the size, so that a ped far away does not flicker.
        while (levels[^1] is { } last && (last.Width > 1 || last.Height > 1))
            levels.Add(Half(last));
        Levels = levels;
    }

    public IReadOnlyList<Level> Levels { get; }
    public int Width => Levels[0].Width;
    public int Height => Levels[0].Height;

    private static Level Half(Level from)
    {
        int width = Math.Max(1, from.Width / 2), height = Math.Max(1, from.Height / 2);
        var pixels = new uint[width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            int x0 = Math.Min(x * 2, from.Width - 1), x1 = Math.Min(x * 2 + 1, from.Width - 1);
            int y0 = Math.Min(y * 2, from.Height - 1) * from.Width, y1 = Math.Min(y * 2 + 1, from.Height - 1) * from.Width;
            uint a = from.Pixels[y0 + x0], b = from.Pixels[y0 + x1], c = from.Pixels[y1 + x0], d = from.Pixels[y1 + x1];
            uint result = 0;
            for (var shift = 0; shift < 32; shift += 8)
                result |= ((a >> shift & 255) + (b >> shift & 255) + (c >> shift & 255) + (d >> shift & 255) + 2) / 4 << shift;
            pixels[y * width + x] = result;
        }
        return new Level(width, height, pixels);
    }
}
