using System.Numerics;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>Three bones that bend in one joint: shoulder-elbow-hand or hip-knee-foot.</summary>
/// <param name="Bend">Which way the lower part goes when the joint bends in the rest pose.</param>
internal sealed record Limb(string Name, bool Right, bool IsArm, int Upper, int Lower, int End, Vector3 Bend);

/// <summary>
/// What the tools know about a humanoid GTA skeleton: where the limbs and fingers are, how to put a hand or
/// foot at a point (inverse kinematics), turn a palm and shape the fingers. All of it is derived from the rest
/// pose, so it does not depend on how the local axes of the bones happen to lie.
/// </summary>
internal sealed class Body
{
    private static readonly string[] FingerNames = ["thumb", "index", "middle", "ring", "pinky"];

    // How far each of the three joints of a finger bends (degrees): for the four fingers and for the thumb.
    private static readonly Dictionary<string, (float[] Finger, float[] Thumb, string[] Straight)> Shapes = new()
    {
        ["open"] = ([0, 0, 0], [0, 0, 0], []),
        ["relaxed"] = ([15, 25, 15], [8, 10, 10], []),
        ["fist"] = ([75, 90, 65], [20, 35, 45], []),
        ["point"] = ([75, 90, 65], [20, 35, 45], ["index"]),
        ["thumbs_up"] = ([75, 90, 65], [0, 0, 0], ["thumb"]),
        ["victory"] = ([75, 90, 65], [25, 40, 45], ["index", "middle"]),
        ["cup"] = ([30, 35, 25], [15, 20, 20], []),
        // Fingers round the edge of something flat that is held from below, thumb lying along its face.
        ["hook"] = ([70, -13, -22], [-26, -6, 0], []),
    };

    private readonly Dictionary<string, int> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Pose _rest;

    public Body(Skeleton skeleton)
    {
        Skeleton = skeleton;
        for (var i = 0; i < skeleton.Bones.Count; i++) _names.TryAdd(skeleton.Bones[i].Name, i);
        _rest = Pose.At(skeleton);
    }

    public Skeleton Skeleton { get; }

    public static IEnumerable<string> ShapeNames => Shapes.Keys;

    public int Find(string name) => _names.GetValueOrDefault(name, -1);

    private int Need(string name) => Find(name) is var bone and >= 0
        ? bone
        : throw new InvalidOperationException($"This skeleton has no bone {name}; this operation needs a humanoid GTA ped.");

    public Limb Arm(bool right)
    {
        var side = right ? "R" : "L";
        return new Limb(right ? "right arm" : "left arm", right, true, Need($"SKEL_{side}_UpperArm"),
            Need($"SKEL_{side}_Forearm"), Need($"SKEL_{side}_Hand"), Directions.Forward);
    }

    public Limb Leg(bool right)
    {
        var side = right ? "R" : "L";
        return new Limb(right ? "right leg" : "left leg", right, false, Need($"SKEL_{side}_Thigh"),
            Need($"SKEL_{side}_Calf"), Need($"SKEL_{side}_Foot"), Directions.Back);
    }

    /// <summary>
    /// Where elbows and knees point when nothing is said. It turns with the chest or the pelvis, so the joints
    /// still bend naturally when the ped lies down or hangs upside down.
    /// </summary>
    public Vector3 DefaultPole(Pose pose, Limb limb)
    {
        var usual = Vector3.Normalize(limb.IsArm
            ? (limb.Right ? Directions.Right : Directions.Left) * 0.35f + Directions.Back * 0.7f + Directions.Down
            : Directions.Forward);
        var trunk = Find(limb.IsArm ? "SKEL_Spine3" : "SKEL_Pelvis");
        if (trunk < 0) return usual;
        var turn = Quaternion.Concatenate(Quaternion.Inverse(_rest.WorldRotation(trunk)), pose.WorldRotation(trunk));
        return Vector3.Transform(usual, turn);
    }

    public float Length(Limb limb) =>
        Vector3.Distance(_rest.Position(limb.Upper), _rest.Position(limb.Lower)) +
        Vector3.Distance(_rest.Position(limb.Lower), _rest.Position(limb.End));

    /// <summary>
    /// Bends a limb so its end is at the target, with the elbow or knee towards the pole. The hand or foot
    /// keeps its own local rotation. Returns how far the target is beyond reach (0 when reached).
    /// </summary>
    public float Reach(Pose pose, Limb limb, Vector3 target, Vector3 pole)
    {
        Vector3 s0 = _rest.Position(limb.Upper), e0 = _rest.Position(limb.Lower), h0 = _rest.Position(limb.End);
        Vector3 u0 = Vector3.Normalize(e0 - s0), l0 = Vector3.Normalize(h0 - e0);
        var bend = Orthogonal(limb.Bend, u0);
        var hinge = Vector3.Normalize(Vector3.Cross(u0, bend));

        // The same directions seen from inside the bones.
        var fromUpper = Quaternion.Inverse(_rest.WorldRotation(limb.Upper));
        var fromLower = Quaternion.Inverse(_rest.WorldRotation(limb.Lower));

        var start = pose.Position(limb.Upper);
        float a = Vector3.Distance(s0, e0), b = Vector3.Distance(e0, h0);
        var to = target - start;
        var wanted = to.Length();
        var distance = Math.Clamp(wanted, MathF.Abs(a - b) + 0.01f, (a + b) * 0.9995f);
        var direction = wanted > 1e-5f ? to / wanted : u0;
        var side = Orthogonal(pole, direction);

        var cos = Math.Clamp((a * a + distance * distance - b * b) / (2 * a * distance), -1f, 1f);
        var middle = start + a * (cos * direction + MathF.Sqrt(1 - cos * cos) * side);
        var end = start + distance * direction;

        var upper = Vector3.Normalize(middle - start);
        var bent = Orthogonal(-side, upper);
        pose.SetWorldRotation(limb.Upper, Align(Vector3.Transform(u0, fromUpper), Vector3.Transform(bend, fromUpper), upper, bent));
        pose.SetWorldRotation(limb.Lower, Align(Vector3.Transform(l0, fromLower), Vector3.Transform(hinge, fromLower),
            Vector3.Normalize(end - middle), Vector3.Normalize(Vector3.Cross(upper, bent))));

        return Math.Max(0, wanted - (a + b));
    }

    /// <summary>Where the elbow or knee points now.</summary>
    public Vector3 Pole(Pose pose, Limb limb)
    {
        Vector3 start = pose.Position(limb.Upper), middle = pose.Position(limb.Lower), end = pose.Position(limb.End);
        var line = end - start;
        var off = middle - start;
        if (line.LengthSquared() > 1e-8f) off -= line * (Vector3.Dot(off, line) / line.LengthSquared());
        return off.Length() > 0.02f ? Vector3.Normalize(off) : DefaultPole(pose, limb);
    }

    /// <summary>How far the joint is bent (degrees); negative means it bends the wrong way.</summary>
    public float Flexion(Pose pose, Limb limb)
    {
        Vector3 s0 = _rest.Position(limb.Upper), e0 = _rest.Position(limb.Lower);
        var u0 = Vector3.Normalize(e0 - s0);
        var hinge = Vector3.Normalize(Vector3.Cross(u0, Orthogonal(limb.Bend, u0)));
        var now = Vector3.Transform(Vector3.Transform(hinge, Quaternion.Inverse(_rest.WorldRotation(limb.Upper))),
            pose.WorldRotation(limb.Upper));

        var upper = Vector3.Normalize(pose.Position(limb.Lower) - pose.Position(limb.Upper));
        var lower = Vector3.Normalize(pose.Position(limb.End) - pose.Position(limb.Lower));
        var angle = Degrees(upper, lower);
        return Vector3.Dot(Vector3.Cross(upper, lower), now) >= 0 ? angle : -angle;
    }

    /// <summary>
    /// Lowers the arms to hang at the sides. The rest pose of the model holds them far out, which nobody does
    /// when just standing, so animations start and end with this instead.
    /// </summary>
    public void Stand(Pose pose)
    {
        foreach (var right in new[] { true, false })
        {
            var side = right ? "R" : "L";
            if (Find($"SKEL_{side}_UpperArm") < 0 || Find($"SKEL_{side}_Forearm") < 0 || Find($"SKEL_{side}_Hand") < 0) continue;
            var arm = Arm(right);
            var outward = right ? Directions.Right : Directions.Left;
            var target = pose.Position(arm.Upper) +
                         Vector3.Normalize(outward * 0.17f + Directions.Down + Directions.Forward * 0.06f) * (Length(arm) * 0.993f);
            Reach(pose, arm, target, Directions.Back + outward * 0.2f);
            pose.Rotations[arm.End] = Skeleton.Bones[arm.End].Rotation;
            if (!HasHand(right)) continue;
            Orient(pose, right, null, -outward);
            Shape(pose, right, "relaxed");
        }
    }

    // ---- hands -----------------------------------------------------------------------------------------------

    public bool HasHand(bool right) => Find($"SKEL_{(right ? "R" : "L")}_Finger20") >= 0 &&
                                       Find($"SKEL_{(right ? "R" : "L")}_Finger10") >= 0 &&
                                       Find($"SKEL_{(right ? "R" : "L")}_Finger40") >= 0;

    private int FingerBone(bool right, int finger, int joint) => Find($"SKEL_{(right ? "R" : "L")}_Finger{finger}{joint}");

    /// <summary>Direction of the fingers and of the palm in the rest pose (world space).</summary>
    private (Vector3 Fingers, Vector3 Palm) RestHand(bool right)
    {
        var side = right ? "R" : "L";
        var hand = _rest.Position(Need($"SKEL_{side}_Hand"));
        var fingers = Vector3.Normalize(_rest.Position(Need($"SKEL_{side}_Finger20")) - hand);
        var across = _rest.Position(Need($"SKEL_{side}_Finger10")) - _rest.Position(Need($"SKEL_{side}_Finger40"));
        var palm = right ? Vector3.Cross(across, fingers) : Vector3.Cross(fingers, across);
        return (fingers, Orthogonal(palm, fingers));
    }

    public (Vector3 Fingers, Vector3 Palm) Hand(Pose pose, bool right)
    {
        var (fingers, palm) = RestHand(right);
        var bone = Arm(right).End;
        var turn = Quaternion.Concatenate(Quaternion.Inverse(_rest.WorldRotation(bone)), pose.WorldRotation(bone));
        return (Vector3.Transform(fingers, turn), Vector3.Transform(palm, turn));
    }

    /// <summary>
    /// Turns a hand so the palm and/or the fingers point where asked. The palm wins when both cannot be met.
    /// Half of the twist goes to the forearm, as in a real arm, so the wrist does not look wrung out.
    /// </summary>
    public void Orient(Pose pose, bool right, Vector3? fingers, Vector3? palm)
    {
        if (fingers is null && palm is null) return;
        var arm = Arm(right);
        var (restFingers, restPalm) = RestHand(right);
        var inside = Quaternion.Inverse(_rest.WorldRotation(arm.End));
        var localFingers = Vector3.Transform(restFingers, inside);
        var localPalm = Vector3.Transform(restPalm, inside);

        var current = pose.WorldRotation(arm.End);
        var target = palm is { } p
            ? Align(localPalm, localFingers, p, fingers ?? Vector3.Transform(localFingers, current))
            : Align(localFingers, localPalm, fingers!.Value, Vector3.Transform(localPalm, current));

        var axis = Vector3.Normalize(pose.Position(arm.End) - pose.Position(arm.Lower));
        var change = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Inverse(current), target));
        if (change.W < 0) change = Quaternion.Negate(change);
        var along = Vector3.Dot(new Vector3(change.X, change.Y, change.Z), axis);
        var twist = 2 * MathF.Atan2(along, change.W);
        pose.SetWorldRotation(arm.Lower, Quaternion.Concatenate(pose.WorldRotation(arm.Lower),
            Quaternion.CreateFromAxisAngle(axis, twist / 2)));

        pose.SetWorldRotation(arm.End, target);
    }

    /// <summary>Bends the fingers into a named shape.</summary>
    public void Shape(Pose pose, bool right, string shape)
    {
        if (!Shapes.TryGetValue(shape.Trim().ToLowerInvariant(), out var angles))
            throw new ArgumentException($"Unknown hand shape \"{shape}\". Use: {string.Join(", ", Shapes.Keys)}.");
        if (!HasHand(right)) throw new InvalidOperationException("This skeleton has no finger bones.");
        var (_, palm) = RestHand(right);

        for (var finger = 0; finger < FingerNames.Length; finger++)
        {
            var straight = angles.Straight.Contains(FingerNames[finger]);
            for (var joint = 0; joint < 3; joint++)
            {
                var bone = FingerBone(right, finger, joint);
                if (bone < 0) continue;
                var amount = straight ? 0 : finger == 0 ? angles.Thumb[joint] : angles.Finger[joint];

                // Along the bone: to the next joint, or for the tip the way the previous segment goes.
                var next = joint < 2 ? FingerBone(right, finger, joint + 1) : -1;
                var along = next >= 0
                    ? _rest.Position(next) - _rest.Position(bone)
                    : _rest.Position(bone) - _rest.Position(FingerBone(right, finger, joint - 1));
                // Fingers close onto the palm; the thumb folds across it, towards the little finger.
                // A negative thumb angle lifts it off the palm instead, to lie on something held.
                var towards = finger == 0 && amount >= 0 && FingerBone(right, 4, 0) >= 0
                    ? _rest.Position(FingerBone(right, 4, 0)) - _rest.Position(bone) + palm * 0.02f
                    : palm;
                var axis = Vector3.Cross(along, towards);
                if (axis.LengthSquared() < 1e-10f) continue;

                var local = Vector3.Transform(Vector3.Normalize(axis), Quaternion.Inverse(_rest.WorldRotation(bone)));
                pose.Rotations[bone] = Quaternion.Normalize(Quaternion.Concatenate(
                    Quaternion.CreateFromAxisAngle(local, amount * MathF.PI / 180), Skeleton.Bones[bone].Rotation));
            }
        }
    }

    // ---- geometry --------------------------------------------------------------------------------------------

    /// <summary>The part of a vector at a right angle to a direction, as a unit vector.</summary>
    public static Vector3 Orthogonal(Vector3 vector, Vector3 direction)
    {
        var result = vector - direction * Vector3.Dot(vector, direction);
        if (result.LengthSquared() > 1e-6f) return Vector3.Normalize(result);
        // The vector runs along the direction: any perpendicular will do, but always the same one.
        var other = MathF.Abs(direction.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY;
        return Vector3.Normalize(Vector3.Cross(direction, other));
    }

    /// <summary>The rotation that takes direction a0 to a1 and, as far as it can, b0 to b1.</summary>
    private static Quaternion Align(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1)
    {
        static Matrix4x4 Basis(Vector3 a, Vector3 b)
        {
            var x = Vector3.Normalize(a);
            var y = Orthogonal(b, x);
            var z = Vector3.Cross(x, y);
            return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        }

        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Matrix4x4.Transpose(Basis(a0, b0)) * Basis(a1, b1)));
    }

    public static float Degrees(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / MathF.PI;
}
