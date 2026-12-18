using System.Numerics;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>Space in which a rotation axis is given.</summary>
public enum RotationSpace
{
    /// <summary>The bone's own axes (they turn with the bone).</summary>
    Local,

    /// <summary>The axes of the bone's parent.</summary>
    Parent,

    /// <summary>The axes of the model's world: X to the ped's left, Y to its back, Z up (a ped faces -Y).</summary>
    World,
}

/// <summary>Posing maths shared by every tool. Angles are in degrees; positive is counter-clockwise looking at the origin from the axis tip.</summary>
public static class Rig
{
    /// <summary>
    /// Axis from x, y, z (optionally negative) in any space, or a direction word seen from the ped
    /// (right, left, forward, back, up, down) in world space. In the model's world space a ped faces -Y,
    /// so its right is -X; the words hide that.
    /// </summary>
    public static Vector3 Axis(string axis, RotationSpace space)
    {
        var name = axis.Trim().ToLowerInvariant();
        switch (name)
        {
            case "x" or "+x": return Vector3.UnitX;
            case "-x": return -Vector3.UnitX;
            case "y" or "+y": return Vector3.UnitY;
            case "-y": return -Vector3.UnitY;
            case "z" or "+z": return Vector3.UnitZ;
            case "-z": return -Vector3.UnitZ;
        }
        var direction = name switch
        {
            "right" => -Vector3.UnitX,
            "left" => Vector3.UnitX,
            "forward" => -Vector3.UnitY,
            "back" or "backward" => Vector3.UnitY,
            "up" => Vector3.UnitZ,
            "down" => -Vector3.UnitZ,
            _ => throw new ArgumentException(
                $"Unknown axis \"{axis}\". Use x, y, z (or -x, -y, -z); with space=world also right, left, forward, back, up, down."),
        };
        if (space != RotationSpace.World)
            throw new ArgumentException($"\"{axis}\" is a world direction; use space=world, or give the axis as x, y or z.");
        return direction;
    }

    public static RotationSpace Space(string? space) => (space ?? "local").Trim().ToLowerInvariant() switch
    {
        "local" or "bone" => RotationSpace.Local,
        "parent" => RotationSpace.Parent,
        "world" => RotationSpace.World,
        _ => throw new ArgumentException($"Unknown space \"{space}\". Use local, parent or world."),
    };

    /// <summary>The bone's local rotation at a frame (the rest pose when it has no keys).</summary>
    public static Quaternion LocalRotation(Skeleton skeleton, AnimationClip clip, int bone, float frame) =>
        clip.Rotation(bone, frame) ?? skeleton.Bones[bone].Rotation;

    /// <summary>The bone's local rotation after turning it by <paramref name="degrees"/> around <paramref name="axis"/>.</summary>
    public static Quaternion Rotated(Skeleton skeleton, AnimationClip clip, int bone, int frame, Vector3 axis,
        float degrees, RotationSpace space, Matrix4x4[]? world = null)
    {
        var current = LocalRotation(skeleton, clip, bone, frame);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180f);
        Quaternion result;
        switch (space)
        {
            case RotationSpace.Local:
                result = Quaternion.Concatenate(turn, current);
                break;
            case RotationSpace.Parent:
                result = Quaternion.Concatenate(current, turn);
                break;
            default:
                var parent = skeleton.Bones[bone].Parent;
                if (parent < 0)
                {
                    result = Quaternion.Concatenate(current, turn);
                    break;
                }
                world ??= skeleton.World(clip, frame);
                var parentWorld = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(world[parent]));
                // Into the parent's frame, turn there, and back out again.
                result = Quaternion.Concatenate(Quaternion.Concatenate(Quaternion.Concatenate(current, parentWorld), turn),
                    Quaternion.Inverse(parentWorld));
                break;
        }
        return Quaternion.Normalize(result);
    }

    /// <summary>
    /// Turns a bone on every frame from <paramref name="start"/> to <paramref name="end"/>. With <paramref name="ramp"/>
    /// the turn grows from 0 to the full angle over the range (a smooth movement); with <paramref name="hold"/> the
    /// frames after the range keep the full angle until the end of the clip. Every touched frame gets a key.
    /// </summary>
    public static void Rotate(Skeleton skeleton, AnimationClip clip, int bone, Vector3 axis, float degrees,
        RotationSpace space, int start, int end, bool ramp, bool hold)
    {
        var last = hold ? clip.FrameCount - 1 : end;
        // Compute everything first so a frame's result never depends on an earlier edit of this call.
        var results = new List<(int Frame, Quaternion Rotation)>();
        for (var frame = start; frame <= last; frame++)
        {
            var share = !ramp || end == start ? 1f : Math.Clamp((frame - start) / (float)(end - start), 0f, 1f);
            results.Add((frame, Rotated(skeleton, clip, bone, frame, axis, degrees * share, space)));
        }
        foreach (var (frame, rotation) in results) clip.SetRotation(bone, frame, rotation);
    }

    public static Vector3 WorldPosition(Skeleton skeleton, AnimationClip clip, int bone, float frame) =>
        skeleton.World(clip, frame)[bone].Translation;

    /// <summary>The bone's local X, Y and Z axes expressed in world space.</summary>
    public static (Vector3 X, Vector3 Y, Vector3 Z) WorldAxes(Matrix4x4 world) => (
        Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, world)),
        Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, world)),
        Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, world)));
}
