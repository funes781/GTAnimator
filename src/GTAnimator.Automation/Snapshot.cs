using System.Numerics;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>
/// Pictures of the animation for an AI to look at: a sheet with one row per view and one column per frame.
/// Left arm and leg are green, right ones red, and every tile is labelled with its frame number.
/// </summary>
internal static class Snapshot
{
    private const uint Background = 0xEBEBEB, Floor = 0x9A9A9A, Ink = 0x202020, Divider = 0xBBBBBB;
    private const uint Body = 0xC4BEB8, LeftColor = 0x49A84F, RightColor = 0xE25C48, PropColor = 0x4F74C8;
    private const float Distance = 8;

    public static readonly string[] Views = ["front", "three_quarter", "right", "left", "back", "top"];

    // 3x5 digits, one bit per pixel, top row first.
    private static readonly int[] Digits =
        [0x7B6F, 0x2C97, 0x73E7, 0x73CF, 0x5BC9, 0x79CF, 0x79EF, 0x7249, 0x7BEF, 0x7BCF];

    /// <param name="centre">The point in the middle of each tile.</param>
    /// <param name="height">How many meters fit in the height of a tile.</param>
    public static byte[] Sheet(Skeleton skeleton, PedModel? model, AnimationClip clip, IReadOnlyList<int> frames,
        IReadOnlyList<string> views, int tileWidth, int tileHeight, Func<Matrix4x4[], Vector3> centre, float height, float floor,
        PropModel? prop = null, Func<Matrix4x4[], Matrix4x4>? propPlace = null)
    {
        var width = tileWidth * frames.Count;
        var sheet = new uint[width * tileHeight * views.Count];
        Array.Fill(sheet, Background);

        var rasterizer = new Rasterizer();
        // "front" is the ped's front, also in game animations, where it faces the other way.
        var heading = Pose.Heading(skeleton, clip);
        var bind = skeleton.World();
        var colors = model?.Meshes.Select(mesh => Enumerable.Range(0, mesh.Positions.Length)
            .Select(v => SideColor(skeleton, Dominant(mesh, v))).ToArray()).ToArray();
        // The prop is drawn as one more rigid bone after the ped's, in a colour of its own.
        var meshes = model?.Meshes.ToList() ?? [];
        if (prop is not null)
        {
            var extra = prop.Rigid(model is null ? 0 : skeleton.Bones.Count).ToList();
            colors = [.. colors ?? [], .. extra.Select(m => Enumerable.Repeat(PropColor, m.Positions.Length).ToArray())];
            meshes.AddRange(extra);
        }

        for (var row = 0; row < views.Count; row++)
        for (var column = 0; column < frames.Count; column++)
        {
            var pose = Pose.Facing(skeleton, clip, frames[column], heading).World();
            var (right, up, forward) = Axes(views[row]);
            var eye = centre(pose) - forward * Distance;
            var camera = new Matrix4x4(
                right.X, up.X, forward.X, 0,
                right.Y, up.Y, forward.Y, 0,
                right.Z, up.Z, forward.Z, 0,
                -Vector3.Dot(right, eye), -Vector3.Dot(up, eye), -Vector3.Dot(forward, eye), 1);
            var focal = tileHeight * Distance / height;

            Vector2? Project(Vector3 point)
            {
                var p = Vector3.Transform(point, camera);
                return p.Z < 0.1f ? null
                    : new Vector2(tileWidth / 2f + p.X * focal / p.Z, tileHeight / 2f - p.Y * focal / p.Z);
            }

            var tile = new uint[tileWidth * tileHeight];
            Array.Fill(tile, Background);
            for (var i = -4; i <= 4; i++)
            {
                var o = i * 0.25f;
                Line(tile, tileWidth, Project(new Vector3(o, -1, floor)), Project(new Vector3(o, 1, floor)), Floor, 1);
                Line(tile, tileWidth, Project(new Vector3(-1, o, floor)), Project(new Vector3(1, o, floor)), Floor, 1);
            }

            if (model is null)
                for (var i = 0; i < skeleton.Bones.Count; i++)
                {
                    var parent = skeleton.Bones[i].Parent;
                    if (parent < 0 || !skeleton.Bones[i].Name.StartsWith("SKEL_", StringComparison.OrdinalIgnoreCase)) continue;
                    var color = SideColor(skeleton, i);
                    Line(tile, tileWidth, Project(pose[parent].Translation), Project(pose[i].Translation),
                        color == Body ? Ink : color, 2);
                }

            if (meshes.Count > 0)
            {
                var bones = new List<Matrix4x4>();
                if (model is not null)
                    for (var i = 0; i < pose.Length; i++)
                    {
                        Matrix4x4.Invert(bind[i], out var inverse);
                        bones.Add(inverse * pose[i]);
                    }
                if (prop is not null) bones.Add(propPlace!(pose));
                var pixels = rasterizer.Render(meshes, bones.ToArray(), camera, tileWidth, tileHeight, focal, colors);
                for (var i = 0; i < pixels.Length; i++)
                    if (pixels[i] != 0) tile[i] = pixels[i] & 0xFFFFFF;
            }

            Number(tile, tileWidth, frames[column], 6, 6);
            for (var y = 0; y < tileHeight; y++)
            {
                var target = (row * tileHeight + y) * width + column * tileWidth;
                Array.Copy(tile, y * tileWidth, sheet, target, tileWidth);
                if (column > 0) sheet[target] = Divider;
                if (row > 0 && y == 0) Array.Fill(sheet, Divider, target, tileWidth);
            }
        }
        return Png.Encode(sheet, width, tileHeight * views.Count);
    }

    /// <summary>Camera axes: to the right of the picture, up in the picture and into it.</summary>
    private static (Vector3 Right, Vector3 Up, Vector3 Forward) Axes(string view)
    {
        if (view == "top") return (Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ);
        var forward = view switch
        {
            "front" => Directions.Back,
            "back" => Directions.Forward,
            // Standing on that side of the ped, looking at it.
            "right" => Directions.Left,
            "left" => Directions.Right,
            "three_quarter" => Vector3.Normalize(Directions.Back + Directions.Left * 0.8f),
            _ => throw new ArgumentException($"Unknown view \"{view}\". Use: {string.Join(", ", Views)}."),
        };
        return (Vector3.Cross(forward, Vector3.UnitZ), Vector3.UnitZ, forward);
    }

    private static int Dominant(Mesh mesh, int vertex)
    {
        var best = vertex * 4;
        for (var i = best + 1; i < vertex * 4 + 4; i++)
            if (mesh.Weights[i] > mesh.Weights[best]) best = i;
        return mesh.Bones[best];
    }

    private static uint SideColor(Skeleton skeleton, int bone)
    {
        // Helper bones carry parts of the mesh too; the nearest named ancestor tells the side.
        var name = skeleton.Bones[bone].Name;
        var limb = name.Contains("Arm", StringComparison.OrdinalIgnoreCase) || name.Contains("Hand", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Finger", StringComparison.OrdinalIgnoreCase) || name.Contains("Thigh", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Calf", StringComparison.OrdinalIgnoreCase) || name.Contains("Foot", StringComparison.OrdinalIgnoreCase);
        if (!limb) return Body;
        return name.Contains("_L_", StringComparison.OrdinalIgnoreCase) ? LeftColor
            : name.Contains("_R_", StringComparison.OrdinalIgnoreCase) ? RightColor
            : Body;
    }

    private static void Line(uint[] tile, int width, Vector2? from, Vector2? to, uint color, int thickness)
    {
        if (from is not { } a || to is not { } b) return;
        var steps = (int)Math.Min(4000, Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))) + 1;
        var height = tile.Length / width;
        for (var i = 0; i <= steps; i++)
        {
            var p = Vector2.Lerp(a, b, i / (float)steps);
            for (var dy = 0; dy < thickness; dy++)
            for (var dx = 0; dx < thickness; dx++)
            {
                int x = (int)p.X + dx, y = (int)p.Y + dy;
                if (x >= 0 && y >= 0 && x < width && y < height) tile[y * width + x] = color;
            }
        }
    }

    private static void Number(uint[] tile, int width, int number, int left, int top)
    {
        const int scale = 3;
        foreach (var character in number.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            var glyph = Digits[character - '0'];
            for (var y = 0; y < 5 * scale; y++)
            for (var x = 0; x < 3 * scale; x++)
                if ((glyph >> (14 - (y / scale * 3 + x / scale)) & 1) != 0)
                    tile[(top + y) * width + left + x] = Ink;
            left += 4 * scale;
        }
    }
}
