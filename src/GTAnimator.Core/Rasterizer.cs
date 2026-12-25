using System.Numerics;

namespace GTAnimator.Core;

/// <summary>
/// Software rasterizer for models (depth buffer, textures, simple shading). Needs no graphics card and renders
/// horizontal bands of the image in parallel. Pixels are 0xAARRGGBB, row by row; empty ones stay 0.
/// </summary>
public sealed class Rasterizer
{
    private const uint Grey = 0xC4BEB8;

    private uint[] _pixels = [];
    private float[] _depth = [];
    private Vector3[][] _positions = [], _normals = [], _screen = [];
    private float[][] _light = [];
    private Vector2[][] _uv = []; // texture coordinates divided by depth, so they can be interpolated on screen
    private IReadOnlyList<Mesh> _meshes = [];

    /// <param name="bones">Transforms from the rest pose to the current one.</param>
    /// <param name="camera">World → camera: X right, Y up, Z into the screen.</param>
    /// <param name="focal">Focal length in pixels.</param>
    /// <param name="colors">0xRRGGBB per mesh and vertex, over its texture; a mesh with none keeps its own look.</param>
    /// <param name="textured">Whether meshes show their textures; without them they are grey.</param>
    public uint[] Render(IReadOnlyList<Mesh> meshes, Matrix4x4[] bones, Matrix4x4 camera, int width, int height,
        float focal, uint[]?[]? colors = null, bool textured = true)
    {
        if (_pixels.Length != width * height)
        {
            _pixels = new uint[width * height];
            _depth = new float[width * height];
        }
        if (_meshes != meshes)
        {
            _meshes = meshes;
            T[][] PerVertex<T>() => meshes.Select(m => new T[m.Positions.Length]).ToArray();
            (_positions, _normals, _screen, _light, _uv) =
                (PerVertex<Vector3>(), PerVertex<Vector3>(), PerVertex<Vector3>(), PerVertex<float>(), PerVertex<Vector2>());
        }

        Parallel.For(0, meshes.Count, i =>
        {
            meshes[i].Skin(bones, _positions[i], _normals[i]);
            for (var v = 0; v < _positions[i].Length; v++)
            {
                var p = Vector3.Transform(_positions[i][v], camera);
                // The third component is 1/z: linear on screen, larger = closer. 0 marks a vertex behind the camera.
                _screen[i][v] = p.Z < 0.1f ? default
                    : new Vector3(width / 2f + p.X * focal / p.Z, height / 2f - p.Y * focal / p.Z, 1 / p.Z);

                // Light from behind the viewer, slightly from above; both sides of a triangle are lit the same.
                var n = Vector3.Normalize(Vector3.TransformNormal(_normals[i][v], camera));
                var lambert = MathF.Abs(Vector3.Dot(n, Vector3.Normalize(new Vector3(-0.3f, 0.45f, -0.85f))));
                _light[i][v] = float.IsFinite(lambert) ? 0.28f + 0.72f * lambert : 0.6f;
                if (meshes[i].UVs is { } uvs) _uv[i][v] = uvs[v] * _screen[i][v].Z;
            }
        });

        Array.Clear(_pixels);
        Array.Clear(_depth);
        var bands = Math.Clamp(Environment.ProcessorCount * 2, 1, height);
        Parallel.For(0, bands,
            band => DrawBand(width, height * band / bands, height * (band + 1) / bands, colors, textured));
        return _pixels;
    }

    private void DrawBand(int width, int top, int bottom, uint[]?[]? colors, bool textured)
    {
        for (var mesh = 0; mesh < _meshes.Count; mesh++)
        {
            var triangles = _meshes[mesh].Triangles;
            var screen = _screen[mesh];
            var light = _light[mesh];
            var uv = _uv[mesh];
            var own = colors?[mesh];
            var texture = textured && own is null && _meshes[mesh].UVs is not null ? _meshes[mesh].Texture : null;
            var cutOut = texture is not null && _meshes[mesh].CutOut;
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                Vector3 a = screen[triangles[t]], b = screen[triangles[t + 1]], c = screen[triangles[t + 2]];
                if (a.Z == 0 || b.Z == 0 || c.Z == 0) continue;

                var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (MathF.Abs(area) < 1e-6f) continue;

                var minY = Math.Max(top, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                var maxY = Math.Min(bottom - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
                if (minY > maxY) continue;
                var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
                var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));

                var color = own?[triangles[t]] ?? Grey;
                float red = color >> 16 & 255, green = color >> 8 & 255, blue = color & 255;
                float la = light[triangles[t]], lb = light[triangles[t + 1]], lc = light[triangles[t + 2]];
                // The mip whose pixels are about as big as those of the screen.
                Texture.Level level = default;
                Vector2 ta = default, tb = default, tc = default;
                if (texture is not null)
                {
                    var all = _meshes[mesh].UVs!;
                    Vector2 ab = all[triangles[t + 1]] - all[triangles[t]], ac = all[triangles[t + 2]] - all[triangles[t]];
                    var texels = MathF.Abs(ab.X * ac.Y - ab.Y * ac.X) * texture.Width * texture.Height;
                    var mip = 0.5f * MathF.Log2(texels / MathF.Abs(area));
                    level = texture.Levels[float.IsFinite(mip) ? Math.Clamp((int)mip, 0, texture.Levels.Count - 1) : 0];
                    (ta, tb, tc) = (uv[triangles[t]], uv[triangles[t + 1]], uv[triangles[t + 2]]);
                }

                for (var y = minY; y <= maxY; y++)
                for (var x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                    var v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                    var w = 1 - u - v;
                    if (u < 0 || v < 0 || w < 0) continue;

                    var depth = u * a.Z + v * b.Z + w * c.Z;
                    var at = y * width + x;
                    if (depth <= _depth[at]) continue;

                    var shade = u * la + v * lb + w * lc;
                    if (texture is not null)
                    {
                        var texel = Sample(level, (u * ta + v * tb + w * tc) / depth);
                        if (cutOut && texel >> 24 < 48) continue;
                        (red, green, blue) = (texel >> 16 & 255, texel >> 8 & 255, texel & 255);
                    }
                    _depth[at] = depth;
                    _pixels[at] = 0xFF000000u | (uint)(shade * red) << 16 | (uint)(shade * green) << 8 | (uint)(shade * blue);
                }
            }
        }
    }

    /// <summary>The color at texture coordinates, mixed from the four nearest pixels; the picture repeats.</summary>
    private static uint Sample(Texture.Level level, Vector2 at)
    {
        float x = (at.X - MathF.Floor(at.X)) * level.Width - 0.5f, y = (at.Y - MathF.Floor(at.Y)) * level.Height - 0.5f;
        if (!float.IsFinite(x + y)) return 0xFFC4BEB8;
        int left = (int)MathF.Floor(x), top = (int)MathF.Floor(y);
        uint right = (uint)((x - left) * 256), down = (uint)((y - top) * 256);
        if (left < 0) left += level.Width;
        if (top < 0) top += level.Height;
        var next = left + 1 == level.Width ? 0 : left + 1;
        var row = top * level.Width;
        var below = (top + 1 == level.Height ? 0 : top + 1) * level.Width;
        uint a = level.Pixels[row + left], b = level.Pixels[row + next];
        uint c = level.Pixels[below + left], d = level.Pixels[below + next];

        // Two channels at a time: red with blue, then alpha with green.
        static uint Mix(uint one, uint other, uint part) =>
            ((one & 0x00FF00FF) * (256 - part) + (other & 0x00FF00FF) * part) >> 8 & 0x00FF00FF;
        var redBlue = Mix(Mix(a, b, right), Mix(c, d, right), down);
        var alphaGreen = Mix(Mix(a >> 8, b >> 8, right), Mix(c >> 8, d >> 8, right), down);
        return redBlue | alphaGreen << 8;
    }
}
