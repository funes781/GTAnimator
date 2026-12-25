using System.Numerics;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>One posed skeleton: the local rotation and position of every bone.</summary>
internal sealed class Pose
{
    private Pose(Skeleton skeleton, Quaternion[] rotations, Vector3[] positions)
    {
        Skeleton = skeleton;
        Rotations = rotations;
        Positions = positions;
    }

    public Skeleton Skeleton { get; }
    public Quaternion[] Rotations { get; }
    public Vector3[] Positions { get; }

    /// <summary>The pose of a clip at a frame; without a clip the rest pose.</summary>
    public static Pose At(Skeleton skeleton, AnimationClip? clip = null, float frame = 0)
    {
        var count = skeleton.Bones.Count;
        var rotations = new Quaternion[count];
        var positions = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            rotations[i] = clip?.Rotation(i, frame) ?? skeleton.Bones[i].Rotation;
            positions[i] = clip?.Position(i, frame) ?? skeleton.Bones[i].Offset;
        }
        return new Pose(skeleton, rotations, positions);
    }

    /// <summary>
    /// The turn around the vertical from where the rest pose faces (-Y) to where the clip makes the ped face.
    /// Animations of the game face the other way (+Y), and everything said to the tools is "right" or "forward"
    /// as the ped sees it, so they work on the pose turned back by this.
    /// </summary>
    public static Quaternion Heading(Skeleton skeleton, AnimationClip clip)
    {
        var root = Enumerable.Range(0, skeleton.Bones.Count)
            .FirstOrDefault(i => skeleton.Bones[i].Name == "SKEL_ROOT", -1);
        if (root < 0 || !clip.RotationKeys(root).Any()) return Quaternion.Identity;

        var rest = skeleton.Bones[root].Rotation;
        var forward = Vector3.Zero;
        foreach (var (_, turned) in clip.RotationKeys(root))
            forward += Vector3.Transform(Directions.Forward, Quaternion.Concatenate(Quaternion.Inverse(rest), turned));
        forward.Z = 0;
        // Lying flat: the ped faces the ceiling or the floor, not any way round.
        if (forward.Length() < 0.3f * clip.RotationKeys(root).Count()) return Quaternion.Identity;

        var angle = MathF.Atan2(Vector3.Cross(Directions.Forward, forward).Z, Vector3.Dot(Directions.Forward, forward));
        // The small sway of a walk stays in the animation.
        var straight = MathF.Round(angle / MathF.PI) * MathF.PI;
        if (MathF.Abs(angle - straight) < 0.2f) angle = straight;
        return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
    }

    /// <summary>The pose of a frame as if the ped faced the way the rest pose does.</summary>
    public static Pose Facing(Skeleton skeleton, AnimationClip clip, int frame, Quaternion heading)
    {
        var pose = At(skeleton, clip, frame);
        pose.Turn(Quaternion.Inverse(heading));
        return pose;
    }

    /// <summary>Turns the whole ped around the vertical axis through the origin.</summary>
    public void Turn(Quaternion turn)
    {
        for (var i = 0; i < Skeleton.Bones.Count; i++)
        {
            if (Skeleton.Bones[i].Parent >= 0) continue;
            Rotations[i] = Quaternion.Normalize(Quaternion.Concatenate(Rotations[i], turn));
            Positions[i] = Vector3.Transform(Positions[i], turn);
        }
    }

    public Pose Clone() => new(Skeleton, (Quaternion[])Rotations.Clone(), (Vector3[])Positions.Clone());

    /// <summary>World transforms of all bones.</summary>
    public Matrix4x4[] World()
    {
        var world = new Matrix4x4[Rotations.Length];
        for (var i = 0; i < world.Length; i++)
        {
            var local = Local(i);
            var parent = Skeleton.Bones[i].Parent;
            world[i] = parent < 0 ? local : local * world[parent];
        }
        return world;
    }

    private Matrix4x4 Local(int bone)
    {
        var local = Matrix4x4.CreateFromQuaternion(Rotations[bone]);
        local.Translation = Positions[bone];
        return local;
    }

    /// <summary>World transform of one bone, following only its own chain.</summary>
    public Matrix4x4 WorldOf(int bone)
    {
        var world = Local(bone);
        for (var at = Skeleton.Bones[bone].Parent; at >= 0; at = Skeleton.Bones[at].Parent) world *= Local(at);
        return world;
    }

    public Vector3 Position(int bone) => WorldOf(bone).Translation;

    public Quaternion WorldRotation(int bone)
    {
        var world = Rotations[bone];
        for (var at = Skeleton.Bones[bone].Parent; at >= 0; at = Skeleton.Bones[at].Parent)
            world = Quaternion.Concatenate(world, Rotations[at]);
        return Quaternion.Normalize(world);
    }

    /// <summary>Gives a bone this orientation in the world, whatever its parents do.</summary>
    public void SetWorldRotation(int bone, Quaternion world)
    {
        var parent = Skeleton.Bones[bone].Parent;
        Rotations[bone] = Quaternion.Normalize(parent < 0
            ? world
            : Quaternion.Concatenate(world, Quaternion.Inverse(WorldRotation(parent))));
    }
}
