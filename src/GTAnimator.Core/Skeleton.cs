using System.Numerics;

namespace GTAnimator.Core;

/// <summary>Bone: Offset and Rotation are the rest pose relative to the parent (Z axis up). Tag links it to animations.</summary>
public sealed record Bone(string Name, ushort Tag, int Parent, Vector3 Offset, Quaternion Rotation);

public sealed class Skeleton(IReadOnlyList<Bone> bones)
{
    /// <summary>Bones in order: a parent always comes before its child.</summary>
    public IReadOnlyList<Bone> Bones { get; } = bones;

    /// <summary>World space bone transforms for a frame; without a clip this is the rest pose.</summary>
    public Matrix4x4[] World(AnimationClip? clip = null, float frame = 0)
    {
        var world = new Matrix4x4[Bones.Count];
        for (var i = 0; i < Bones.Count; i++)
        {
            var bone = Bones[i];
            var local = Matrix4x4.CreateFromQuaternion(clip?.Rotation(i, frame) ?? bone.Rotation);
            local.Translation = clip?.Position(i, frame) ?? bone.Offset;
            world[i] = bone.Parent < 0 ? local : local * world[bone.Parent];
        }
        return world;
    }

    /// <summary>World space joint positions for a frame.</summary>
    public Vector3[] Pose(AnimationClip clip, float frame) => World(clip, frame).Select(m => m.Translation).ToArray();
}
