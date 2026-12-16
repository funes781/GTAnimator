using System.Numerics;

namespace GTAnimator.Core;

/// <summary>Kość: Offset i Rotation to poza spoczynkowa względem rodzica (oś Z w górę). Tag łączy ją z animacją.</summary>
public sealed record Bone(string Name, ushort Tag, int Parent, Vector3 Offset, Quaternion Rotation);

public sealed class Skeleton(IReadOnlyList<Bone> bones)
{
    /// <summary>Kości w kolejności: rodzic zawsze przed dzieckiem.</summary>
    public IReadOnlyList<Bone> Bones { get; } = bones;

    /// <summary>Przekształcenia kości do przestrzeni świata dla danej klatki; bez klipu to poza spoczynkowa.</summary>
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

    /// <summary>Pozycje stawów w przestrzeni świata dla danej klatki.</summary>
    public Vector3[] Pose(AnimationClip clip, float frame) => World(clip, frame).Select(m => m.Translation).ToArray();
}
