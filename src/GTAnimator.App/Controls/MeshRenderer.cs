using System.Numerics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GTAnimator.Core;

namespace GTAnimator.App.Controls;

/// <summary>Draws the models into a bitmap for the view, using the software rasterizer.</summary>
public sealed class MeshRenderer
{
    private readonly Rasterizer _rasterizer = new();
    private WriteableBitmap? _bitmap;

    /// <param name="bones">Transforms from the rest pose to the current one.</param>
    /// <param name="camera">World → camera: X right, Y up, Z into the screen.</param>
    /// <param name="focal">Focal length in pixels.</param>
    public WriteableBitmap Render(IReadOnlyList<Mesh> meshes, Matrix4x4[] bones, Matrix4x4 camera, PixelSize size, float focal,
        uint[]?[]? colors = null, bool textured = true)
    {
        if (_bitmap?.PixelSize != size)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(size, new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        var pixels = _rasterizer.Render(meshes, bones, camera, size.Width, size.Height, focal, colors, textured);

        using var target = _bitmap.Lock();
        unsafe
        {
            fixed (uint* source = pixels)
                for (var y = 0; y < size.Height; y++)
                    Buffer.MemoryCopy(source + y * size.Width, (void*)(target.Address + y * target.RowBytes),
                        target.RowBytes, size.Width * 4L);
        }
        return _bitmap;
    }
}
