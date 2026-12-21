using System.Numerics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GTAnimator.Core;

namespace GTAnimator.App.Controls;

/// <summary>
/// Software rasterizer for the character model (depth buffer, untextured shading). Needs no graphics card
/// and renders horizontal bands of the image in parallel.
/// </summary>
public sealed class MeshRenderer
{
    private WriteableBitmap? _bitmap;
    private uint[] _pixels = [];
    private float[] _depth = [];
    private Vector3[][] _positions = [], _normals = [], _screen = [];
    private float[][] _light = [];
    private IReadOnlyList<Mesh> _meshes = [];

    /// <param name="bones">Transforms from the rest pose to the current one.</param>
    /// <param name="camera">World → camera: X right, Y up, Z into the screen.</param>
    /// <param name="focal">Focal length in pixels.</param>
    public WriteableBitmap Render(IReadOnlyList<Mesh> meshes, Matrix4x4[] bones, Matrix4x4 camera, PixelSize size, float focal)
    {
        if (_bitmap?.PixelSize != size)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(size, new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _pixels = new uint[size.Width * size.Height];
            _depth = new float[size.Width * size.Height];
        }
        if (_meshes != meshes)
        {
            _meshes = meshes;
            T[][] PerVertex<T>() => meshes.Select(m => new T[m.Positions.Length]).ToArray();
            (_positions, _normals, _screen, _light) =
                (PerVertex<Vector3>(), PerVertex<Vector3>(), PerVertex<Vector3>(), PerVertex<float>());
        }

        Parallel.For(0, meshes.Count, i =>
        {
            meshes[i].Skin(bones, _positions[i], _normals[i]);
            for (var v = 0; v < _positions[i].Length; v++)
            {
                var p = Vector3.Transform(_positions[i][v], camera);
                // The third component is 1/z: linear on screen, larger = closer. 0 marks a vertex behind the camera.
                _screen[i][v] = p.Z < 0.1f ? default
                    : new Vector3(size.Width / 2f + p.X * focal / p.Z, size.Height / 2f - p.Y * focal / p.Z, 1 / p.Z);

                // Light from behind the viewer, slightly from above; both sides of a triangle are lit the same.
                var n = Vector3.Normalize(Vector3.TransformNormal(_normals[i][v], camera));
                var lambert = MathF.Abs(Vector3.Dot(n, Vector3.Normalize(new Vector3(-0.3f, 0.45f, -0.85f))));
                _light[i][v] = float.IsFinite(lambert) ? 0.28f + 0.72f * lambert : 0.6f;
            }
        });

        Array.Clear(_pixels);
        Array.Clear(_depth);
        var bands = Math.Clamp(Environment.ProcessorCount * 2, 1, size.Height);
        Parallel.For(0, bands, band => DrawBand(size, size.Height * band / bands, size.Height * (band + 1) / bands));

        using var target = _bitmap.Lock();
        unsafe
        {
            fixed (uint* source = _pixels)
                for (var y = 0; y < size.Height; y++)
                    Buffer.MemoryCopy(source + y * size.Width, (void*)(target.Address + y * target.RowBytes),
                        target.RowBytes, size.Width * 4L);
        }
        return _bitmap;
    }

    private void DrawBand(PixelSize size, int top, int bottom)
    {
        for (var mesh = 0; mesh < _meshes.Count; mesh++)
        {
            var triangles = _meshes[mesh].Triangles;
            var screen = _screen[mesh];
            var light = _light[mesh];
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
                var maxX = Math.Min(size.Width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));

                float la = light[triangles[t]], lb = light[triangles[t + 1]], lc = light[triangles[t + 2]];
                for (var y = minY; y <= maxY; y++)
                for (var x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                    var v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                    var w = 1 - u - v;
                    if (u < 0 || v < 0 || w < 0) continue;

                    var depth = u * a.Z + v * b.Z + w * c.Z;
                    var at = y * size.Width + x;
                    if (depth <= _depth[at]) continue;
                    _depth[at] = depth;

                    var shade = u * la + v * lb + w * lc;
                    _pixels[at] = 0xFF000000u | (uint)(shade * 196) << 16 | (uint)(shade * 190) << 8 | (uint)(shade * 184);
                }
            }
        }
    }
}
