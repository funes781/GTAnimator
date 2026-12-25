using System.Numerics;
using System.Text.Json.Nodes;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>
/// Pose-to-pose animation: a list of key poses described by where the hands and feet are and how the body
/// bends, turned into keys on every frame between them.
/// </summary>
internal static class Animator
{
    private static readonly string[] Easings = ["smooth", "linear", "ease_in", "ease_out", "ease_in_out"];
    private static readonly string[] Limbs = ["right_hand", "left_hand", "right_foot", "left_foot"];
    private static readonly string[] KeyFields = ["frame", "rest", "easing", "bones", .. Limbs];

    /// <summary>What a hand or foot was last told, so later keys only have to say what changes.</summary>
    private sealed class Memory
    {
        public Vector3? Pole, Fingers, Palm;
    }

    private sealed record Key(int Frame, string Easing, Pose Pose);

    /// <summary>Writes the animation into the clip; returns notes about targets that could not be met.</summary>
    public static (int First, int Last, List<string> Notes) Run(Body body, AnimationClip clip, JsonArray keys,
        string easing, bool loop, bool plantFeet, IReadOnlySet<int>? only = null)
    {
        CheckEasing(easing);
        if (keys.Count == 0) throw new ArgumentException("\"keys\" is empty: give at least one key pose.");

        var skeleton = body.Skeleton;
        var ordered = keys.Select((node, i) => node as JsonObject
                ?? throw new ArgumentException($"Key {i} must be an object."))
            .Select(key => (Frame: Frame(key, clip), Values: key))
            .OrderBy(k => k.Frame)
            .ToList();
        for (var i = 1; i < ordered.Count; i++)
            if (ordered[i].Frame == ordered[i - 1].Frame)
                throw new ArgumentException($"Two keys are on frame {ordered[i].Frame}.");

        var rest = Pose.At(skeleton);
        var stand = rest.Clone();
        body.Stand(stand);
        var memory = Limbs.ToDictionary(name => name, _ => new Memory());
        var notes = new List<string>();
        // The ped is worked on as if it faced the way the rest pose does, and turned back at the end.
        var heading = Pose.Heading(skeleton, clip);
        var animated = clip.AnimatedBones.Any();
        Pose Before(int frame) => animated ? Pose.Facing(skeleton, clip, frame, heading) : stand.Clone();
        // An empty animation starts from standing, not from the model's arms-out rest pose.
        var current = Before(ordered[0].Frame);
        var poses = new List<Key>();
        // With planted feet every foot keeps its spot in the world until a key sends it elsewhere.
        var spots = new Dictionary<bool, (Vector3 Position, Quaternion Turn, Quaternion OnShin)>();
        void TakeSpots(Pose pose)
        {
            foreach (var right in new[] { true, false })
            {
                var leg = body.Leg(right);
                spots[right] = (pose.Position(leg.End), pose.WorldRotation(leg.End), pose.Rotations[leg.End]);
            }
        }
        if (plantFeet) TakeSpots(current);
        foreach (var (frame, values) in ordered)
        {
            foreach (var (name, _) in values)
                if (!KeyFields.Contains(name))
                    throw new ArgumentException($"Unknown field \"{name}\" in the key on frame {frame}. Allowed: {string.Join(", ", KeyFields)}.");

            current = current.Clone();
            if (values["rest"]?.GetValue<bool>() == true)
            {
                current = stand.Clone();
                foreach (var limb in memory.Values) (limb.Pole, limb.Fingers, limb.Palm) = (null, null, null);
                if (plantFeet) TakeSpots(current);
            }
            if (only is not null)
            {
                // Everything else stays as the animation has it on this frame, so targets follow a moving body.
                Outside(body, values, only, frame);
                var there = Before(frame);
                for (var bone = 0; bone < skeleton.Bones.Count; bone++)
                    if (!only.Contains(bone))
                        (current.Rotations[bone], current.Positions[bone]) = (there.Rotations[bone], there.Positions[bone]);
            }
            var ends = Apply(body, current, rest, stand, values, memory, frame, notes);
            // Turns of the hands and feet themselves go after the limbs are placed, so placing does not undo them.
            foreach (var (bone, change) in ends) ChangeBone(current, rest, bone, change);
            if (plantFeet)
                foreach (var right in new[] { true, false })
                {
                    var leg = body.Leg(right);
                    var name = right ? "right_foot" : "left_foot";
                    var spot = spots[right];
                    if (values[name]?["to"] is not null)
                        spots[right] = (current.Position(leg.End), current.WorldRotation(leg.End), current.Rotations[leg.End]);
                    else
                    {
                        body.Reach(current, leg, spot.Position, memory[name].Pole ?? body.DefaultPole(current, leg));
                        // A foot held in the air sits on its shin as it did; only one on the floor stays level.
                        if (spot.Position.Z > stand.Position(leg.End).Z + 0.03f) current.Rotations[leg.End] = spot.OnShin;
                        else current.SetWorldRotation(leg.End, spot.Turn);
                        foreach (var (bone, change) in ends.Where(e => e.Bone == leg.End)) ChangeBone(current, rest, bone, change);
                    }
                }
            var own = values["easing"]?.GetValue<string>() ?? easing;
            CheckEasing(own);
            poses.Add(new Key(frame, own, current));
        }

        var last = clip.FrameCount - 1;
        if (loop)
        {
            if (poses[0].Frame != 0) throw new ArgumentException("A looping animation needs its first key on frame 0.");
            if (poses[^1].Frame == last) poses[^1] = new Key(last, poses[^1].Easing, poses[0].Pose.Clone());
            else poses.Add(new Key(last, easing, poses[0].Pose.Clone()));
        }

        foreach (var key in poses) key.Pose.Turn(heading);
        Write(body, clip, poses, loop, only);
        var (first, end) = (poses[0].Frame, poses[^1].Frame);
        if (plantFeet && (only is null || only.Contains(body.Leg(true).Upper))) Plant(body, clip, poses, loop);
        return (first, end, notes);
    }

    /// <summary>The bones of the named parts, each with everything that hangs on it.</summary>
    public static HashSet<int> Parts(Body body, IEnumerable<string> names)
    {
        var skeleton = body.Skeleton;
        var tops = new List<int>();
        void Top(params string[] bones)
        {
            var found = bones.Select(body.Find).FirstOrDefault(bone => bone >= 0, -1);
            if (found < 0) throw new ArgumentException($"This skeleton has no bone {bones[0]}.");
            tops.Add(found);
        }

        foreach (var name in names)
            switch (name.Trim().ToLowerInvariant().Replace(' ', '_'))
            {
                case "right_arm": Top("SKEL_R_Clavicle", "SKEL_R_UpperArm"); break;
                case "left_arm": Top("SKEL_L_Clavicle", "SKEL_L_UpperArm"); break;
                case "arms": Top("SKEL_R_Clavicle", "SKEL_R_UpperArm"); Top("SKEL_L_Clavicle", "SKEL_L_UpperArm"); break;
                case "head": Top("SKEL_Neck_1", "SKEL_Head"); break;
                case "upper_body": Top("SKEL_Spine_Root", "SKEL_Spine0"); break;
                case "legs": Top("SKEL_Pelvis"); break;
                default: tops.Add(BoneResolver.Resolve(skeleton, name)); break;
            }

        bool Under(int bone)
        {
            for (; bone >= 0; bone = skeleton.Bones[bone].Parent)
                if (tops.Contains(bone))
                    return true;
            return false;
        }
        var parts = Enumerable.Range(0, skeleton.Bones.Count).Where(Under).ToHashSet();
        if (parts.Count == 0) throw new ArgumentException("\"only\" names no part.");
        return parts;
    }

    /// <summary>A key that changes a part which is not to be changed is a mistake, not something to drop silently.</summary>
    private static void Outside(Body body, JsonObject key, IReadOnlySet<int> only, int frame)
    {
        foreach (var name in Limbs)
        {
            if (key[name] is null) continue;
            var right = name.StartsWith("right", StringComparison.Ordinal);
            var limb = name.EndsWith("hand", StringComparison.Ordinal) ? body.Arm(right) : body.Leg(right);
            if (!only.Contains(limb.Upper))
                throw new ArgumentException($"Frame {frame}: {name} is not among the parts in \"only\".");
        }
        if (key["bones"] is JsonArray bones)
            foreach (var change in bones.OfType<JsonObject>())
                if (change["bone"]?.GetValue<string>() is { } bone && !only.Contains(KeyBone(body, bone)))
                    throw new ArgumentException($"Frame {frame}: \"{bone}\" is not among the parts in \"only\".");
    }

    private static int Frame(JsonObject key, AnimationClip clip)
    {
        var node = key["frame"] ?? throw new ArgumentException("Every key needs a \"frame\".");
        var number = Directions.Number(node, "frame");
        if (number % 1 != 0 || number < 0 || number >= clip.FrameCount)
            throw new ArgumentException($"Key frame {number} is outside the animation (valid: 0 to {clip.FrameCount - 1}).");
        return (int)number;
    }

    private static void CheckEasing(string easing)
    {
        if (!Easings.Contains(easing))
            throw new ArgumentException($"Unknown easing \"{easing}\". Use: {string.Join(", ", Easings)}.");
    }

    // ---- one key pose ----------------------------------------------------------------------------------------

    /// <summary>Applies one key to the pose; returns the changes of hands and feet, to be made after it.</summary>
    private static List<(int Bone, JsonObject Change)> Apply(Body body, Pose pose, Pose rest, Pose stand, JsonObject key,
        Dictionary<string, Memory> memory, int frame, List<string> notes)
    {
        // How the feet are turned compared with the whole body, so they go along when the body is turned over.
        var root = body.Find("SKEL_ROOT");
        Quaternion RootTurn() => root >= 0 ? pose.WorldRotation(root) : Quaternion.Identity;
        var feet = new[] { "right_foot", "left_foot" }.Where(name => key[name] is not null).ToDictionary(name => name,
            name => Quaternion.Concatenate(pose.WorldRotation(body.Leg(name.StartsWith("right", StringComparison.Ordinal)).End),
                Quaternion.Inverse(RootTurn())));
        var ends = new List<(int Bone, JsonObject Change)>();

        // Body first: hands and feet are placed relative to where the torso ends up.
        if (key["bones"] is { } bones)
        {
            var list = bones as JsonArray ?? throw new ArgumentException("\"bones\" must be a list.");
            var changes = list.Select(node => node as JsonObject
                    ?? throw new ArgumentException("Every entry of \"bones\" must be an object."))
                .Select(change => (Bone: KeyBone(body,
                    change["bone"]?.GetValue<string>() ?? throw new ArgumentException("A \"bones\" entry has no \"bone\".")), Change: change))
                .OrderBy(x => x.Bone); // parents come before children
            foreach (var (bone, change) in changes)
                if (body.Skeleton.Bones[bone].Name.EndsWith("Hand", StringComparison.OrdinalIgnoreCase) ||
                    body.Skeleton.Bones[bone].Name.EndsWith("Foot", StringComparison.OrdinalIgnoreCase))
                    ends.Add((bone, change));
                else ChangeBone(pose, rest, bone, change);
        }

        foreach (var name in Limbs)
        {
            if (key[name] is not { } node) continue;
            var values = node as JsonObject ?? throw new ArgumentException($"\"{name}\" must be an object.");
            ChangeLimb(body, pose, stand, name, values, memory[name], frame, notes,
                feet.TryGetValue(name, out var turn) ? Quaternion.Concatenate(turn, RootTurn()) : null);
        }
        return ends;
    }

    /// <summary>
    /// The bone a key means. In GTA skeletons the spine does not hang on the pelvis, so moving or turning
    /// "the pelvis" or "the body" means the root, which carries both the legs and the upper body.
    /// </summary>
    private static int KeyBone(Body body, string name)
    {
        var root = body.Find("SKEL_ROOT");
        if (root >= 0 && name.Trim().ToLowerInvariant() is "body" or "hips" or "root") return root;
        var bone = BoneResolver.Resolve(body.Skeleton, name);
        return root >= 0 && bone == body.Find("SKEL_Pelvis") ? root : bone;
    }

    /// <summary>bend / lean / twist / turn / rotation / move; the angles count from the rest pose.</summary>
    private static void ChangeBone(Pose pose, Pose rest, int bone, JsonObject change)
    {
        var skeleton = pose.Skeleton;
        string[] allowed = ["bone", "bend", "lean", "twist", "turn", "rotation", "move"];
        foreach (var (name, _) in change)
            if (!allowed.Contains(name))
                throw new ArgumentException($"Unknown field \"{name}\" for a bone. Allowed: {string.Join(", ", allowed)}.");

        var turns = new List<Quaternion>();
        void Turn(Vector3 axis, float degrees) =>
            turns.Add(Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180));

        // Positive: bend forward, lean to the ped's right, twist to the ped's right.
        if (change["bend"] is { } bend) Turn(Vector3.UnitX, Directions.Number(bend, "bend"));
        if (change["lean"] is { } lean) Turn(-Vector3.UnitY, Directions.Number(lean, "lean"));
        if (change["twist"] is { } twist) Turn(-Vector3.UnitZ, Directions.Number(twist, "twist"));
        if (change["turn"] is { } turn)
        {
            var spec = turn as JsonObject ?? throw new ArgumentException("\"turn\" must be {axis, degrees}.");
            var axis = Rig.Axis(spec["axis"]?.GetValue<string>() ?? throw new ArgumentException("\"turn\" needs an \"axis\"."),
                RotationSpace.World);
            Turn(axis, Directions.Number(spec["degrees"], "degrees"));
        }

        if (change["rotation"] is { } rotation)
        {
            if (turns.Count > 0) throw new ArgumentException("Give either \"rotation\" or bend/lean/twist/turn for a bone.");
            var angles = rotation as JsonArray ?? throw new ArgumentException("\"rotation\" must be [x, y, z] in degrees.");
            pose.Rotations[bone] = Angles.ToQuaternion(Directions.Vector(angles, "rotation"));
        }
        else if (turns.Count > 0)
        {
            // Turned in the ped's own axes, as measured in the rest pose, so it composes with the parents' motion.
            var world = rest.WorldRotation(bone);
            foreach (var q in turns) world = Quaternion.Concatenate(world, q);
            var parent = skeleton.Bones[bone].Parent;
            pose.Rotations[bone] = Quaternion.Normalize(parent < 0
                ? world
                : Quaternion.Concatenate(world, Quaternion.Inverse(rest.WorldRotation(parent))));
        }

        if (change["move"] is { } move)
        {
            var offset = Directions.Offset(move as JsonObject
                ?? throw new ArgumentException("\"move\" must be like {\"up\": -0.1, \"right\": 0.05}."));
            var parent = skeleton.Bones[bone].Parent;
            if (parent >= 0) offset = Vector3.Transform(offset, Quaternion.Inverse(rest.WorldRotation(parent)));
            pose.Positions[bone] = skeleton.Bones[bone].Offset + offset;
        }
    }

    private static void ChangeLimb(Body body, Pose pose, Pose stand, string name, JsonObject values, Memory memory,
        int frame, List<string> notes, Quaternion? footTurn)
    {
        var right = name.StartsWith("right", StringComparison.Ordinal);
        var isHand = name.EndsWith("hand", StringComparison.Ordinal);
        var limb = isHand ? body.Arm(right) : body.Leg(right);
        string[] allowed = isHand ? ["to", "elbow", "palm", "fingers", "shape"] : ["to", "knee"];
        foreach (var (field, _) in values)
            if (!allowed.Contains(field))
                throw new ArgumentException($"Unknown field \"{field}\" in {name}. Allowed: {string.Join(", ", allowed)}.");

        var joint = isHand ? "elbow" : "knee";
        if (values[joint] is { } pole) memory.Pole = Directions.Parse(pole, right, joint);

        if (values["to"] is { } to || values[joint] is not null)
        {
            var target = values["to"] is { } where ? Target(body, pose, stand, limb, where) : pose.Position(limb.End);
            var beyond = body.Reach(pose, limb, target, memory.Pole ?? body.DefaultPole(pose, limb));
            if (beyond > 0.02f)
                notes.Add($"Frame {frame}: the {limb.Name} cannot reach its target, {beyond * 100:0} cm short " +
                          $"(the limb is {body.Length(limb) * 100:0} cm long).");
            // A hand follows the forearm with a straight wrist; a foot keeps facing the way it did.
            if (isHand) pose.Rotations[limb.End] = body.Skeleton.Bones[limb.End].Rotation;
            // A foot put down on the floor lies flat, whatever it did in the air.
            else if (target.Z <= stand.Position(limb.End).Z + 0.03f && Upright(body, pose))
                pose.SetWorldRotation(limb.End, stand.WorldRotation(limb.End));
            else if (footTurn is { } turn) pose.SetWorldRotation(limb.End, turn);
        }

        if (!isHand) return;
        if (values["shape"] is { } shape) body.Shape(pose, right, shape.GetValue<string>());

        Vector3? Direction(string field, Vector3? before) => values[field] is not { } node ? before
            : node is JsonValue value && value.TryGetValue<string>(out var text) && text == "relaxed" ? null
            : Directions.Parse(node, right, field);

        memory.Palm = Direction("palm", memory.Palm);
        memory.Fingers = Direction("fingers", memory.Fingers);
        if (values["to"] is not null || values[joint] is not null || values["palm"] is not null || values["fingers"] is not null)
            body.Orient(pose, right, memory.Fingers, memory.Palm);
    }

    /// <summary>Whether the body as a whole is within 30 degrees of standing straight.</summary>
    private static bool Upright(Body body, Pose pose)
    {
        var root = body.Find("SKEL_ROOT");
        if (root < 0) return true;
        var turn = Quaternion.Concatenate(Quaternion.Inverse(Pose.At(body.Skeleton).WorldRotation(root)), pose.WorldRotation(root));
        return Vector3.Transform(Vector3.UnitZ, turn).Z > 0.87f;
    }

    /// <summary>[x, y, z], or distances from a reference point: {"from": "head", "right": 0.25, "up": 0.05}.</summary>
    private static Vector3 Target(Body body, Pose pose, Pose stand, Limb limb, JsonNode node)
    {
        if (node is JsonArray array) return Directions.Vector(array, "to");
        var values = node as JsonObject
            ?? throw new ArgumentException("\"to\" must be [x, y, z] or like {\"from\": \"head\", \"right\": 0.25}.");

        var from = values["from"]?.GetValue<string>().Trim().ToLowerInvariant() ?? (limb.IsArm ? "shoulder" : "hip");
        var origin = from switch
        {
            "shoulder" or "hip" => pose.Position(limb.Upper),
            "here" => pose.Position(limb.End),
            // Where this hand or foot is when just standing: feet on their spot, arms hanging.
            "rest" => stand.Position(limb.End),
            _ => pose.Position(BoneResolver.Resolve(body.Skeleton, from)),
        };
        return origin + Directions.Offset(values, "from");
    }

    // ---- frames between the keys -----------------------------------------------------------------------------

    private static void Write(Body body, AnimationClip clip, List<Key> keys, bool loop, IReadOnlySet<int>? only)
    {
        var skeleton = body.Skeleton;
        var (first, last) = (keys[0].Frame, keys[^1].Frame);
        var rest = Pose.At(skeleton);

        for (var bone = 0; bone < skeleton.Bones.Count; bone++)
        {
            if (only is not null && !only.Contains(bone)) continue;
            var rotations = keys.Select(k => k.Pose.Rotations[bone]).ToArray();
            var positions = keys.Select(k => k.Pose.Positions[bone]).ToArray();

            // The keys define the whole pose between them, so motion already there is replaced, not mixed in.
            var turns = keys.Any(k => Differs(k.Pose.Rotations[bone], rest.Rotations[bone])) ||
                        clip.RotationKeys(bone).Any(k => k.Key >= first && k.Key <= last);
            var moves = keys.Any(k => Vector3.DistanceSquared(k.Pose.Positions[bone], rest.Positions[bone]) > 1e-8f) ||
                        clip.PositionKeys(bone).Any(k => k.Key >= first && k.Key <= last);
            if (!turns && !moves) continue;

            var channels = new float[4][];
            if (turns)
            {
                // q and -q are the same rotation; neighbours must be on the same side to blend the short way.
                for (var i = 1; i < rotations.Length; i++)
                    if (Quaternion.Dot(rotations[i - 1], rotations[i]) < 0) rotations[i] = Quaternion.Negate(rotations[i]);
                channels = [rotations.Select(q => q.X).ToArray(), rotations.Select(q => q.Y).ToArray(),
                    rotations.Select(q => q.Z).ToArray(), rotations.Select(q => q.W).ToArray()];
            }
            var moved = moves
                ? new[] { positions.Select(p => p.X).ToArray(), positions.Select(p => p.Y).ToArray(), positions.Select(p => p.Z).ToArray() }
                : null;

            var segment = 0;
            for (var frame = first; frame <= last; frame++)
            {
                while (segment + 2 < keys.Count && frame >= keys[segment + 1].Frame) segment++;
                if (turns)
                    clip.SetRotation(bone, frame, keys.Count == 1 ? rotations[0] : Quaternion.Normalize(new Quaternion(
                        Blend(keys, channels[0], segment, frame, loop), Blend(keys, channels[1], segment, frame, loop),
                        Blend(keys, channels[2], segment, frame, loop), Blend(keys, channels[3], segment, frame, loop))));
                if (moved is not null)
                    clip.SetPosition(bone, frame, keys.Count == 1 ? positions[0] : new Vector3(
                        Blend(keys, moved[0], segment, frame, loop), Blend(keys, moved[1], segment, frame, loop),
                        Blend(keys, moved[2], segment, frame, loop)));
            }
        }
    }

    private static bool Differs(Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) < 0.999999f;

    private static float Blend(List<Key> keys, float[] values, int segment, int frame, bool loop)
    {
        float t0 = keys[segment].Frame, t1 = keys[segment + 1].Frame;
        var t = Math.Clamp((frame - t0) / (t1 - t0), 0, 1);
        float a = values[segment], b = values[segment + 1];
        switch (keys[segment + 1].Easing)
        {
            case "linear": return a + (b - a) * t;
            case "ease_in": return a + (b - a) * t * t;
            case "ease_out": return a + (b - a) * (1 - (1 - t) * (1 - t));
            case "ease_in_out": return a + (b - a) * t * t * (3 - 2 * t);
        }

        // "smooth": a cubic through the keys that never overshoots, stops where the motion turns round and
        // passes the other keys without stopping.
        var h = t1 - t0;
        float m0 = Slope(keys, values, segment, loop), m1 = Slope(keys, values, segment + 1, loop);
        float t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * h * m0 + (-2 * t3 + 3 * t2) * b + (t3 - t2) * h * m1;
    }

    private static float Slope(List<Key> keys, float[] values, int at, bool loop)
    {
        var end = keys.Count - 1;
        float before, after, hBefore, hAfter;
        if (at == 0 || at == end)
        {
            // Without a loop the animation starts and ends standing still.
            if (!loop || keys.Count < 3) return 0;
            (before, hBefore) = (values[end] - values[end - 1], keys[end].Frame - keys[end - 1].Frame);
            (after, hAfter) = (values[1] - values[0], keys[1].Frame - keys[0].Frame);
        }
        else
        {
            (before, hBefore) = (values[at] - values[at - 1], keys[at].Frame - keys[at - 1].Frame);
            (after, hAfter) = (values[at + 1] - values[at], keys[at + 1].Frame - keys[at].Frame);
        }

        float d0 = before / hBefore, d1 = after / hAfter;
        if (d0 * d1 <= 0) return 0;
        float w0 = 2 * hAfter + hBefore, w1 = hAfter + 2 * hBefore;
        return (w0 + w1) / (w0 / d0 + w1 / d1);
    }

    // ---- planted feet ----------------------------------------------------------------------------------------

    /// <summary>
    /// Moves the ankles in straight, eased paths between their places in the key poses and bends the legs to
    /// follow, so a foot that stays put does not sink or slide while the rest of the body moves.
    /// </summary>
    private static void Plant(Body body, AnimationClip clip, List<Key> keys, bool loop)
    {
        var skeleton = body.Skeleton;
        var (first, last) = (keys[0].Frame, keys[^1].Frame);
        foreach (var right in new[] { true, false })
        {
            var leg = body.Leg(right);
            var places = keys.Select(k => k.Pose.Position(leg.End)).ToArray();
            var turns = keys.Select(k => k.Pose.WorldRotation(leg.End)).ToArray();
            var poles = keys.Select(k => body.Pole(k.Pose, leg)).ToArray();
            for (var i = 1; i < turns.Length; i++)
                if (Quaternion.Dot(turns[i - 1], turns[i]) < 0) turns[i] = Quaternion.Negate(turns[i]);
            // How the foot sits on the shin: what a foot in the air keeps, so the ankle moves with the leg.
            var loose = keys.Select(k => k.Pose.Rotations[leg.End]).ToArray();
            for (var i = 1; i < loose.Length; i++)
                if (Quaternion.Dot(loose[i - 1], loose[i]) < 0) loose[i] = Quaternion.Negate(loose[i]);
            var standing = Pose.At(skeleton);
            body.Stand(standing);
            var floor = standing.Position(leg.End).Z;

            float[][] channels =
            [
                places.Select(p => p.X).ToArray(), places.Select(p => p.Y).ToArray(), places.Select(p => p.Z).ToArray(),
                poles.Select(p => p.X).ToArray(), poles.Select(p => p.Y).ToArray(), poles.Select(p => p.Z).ToArray(),
                turns.Select(q => q.X).ToArray(), turns.Select(q => q.Y).ToArray(), turns.Select(q => q.Z).ToArray(),
                turns.Select(q => q.W).ToArray(),
                loose.Select(q => q.X).ToArray(), loose.Select(q => q.Y).ToArray(), loose.Select(q => q.Z).ToArray(),
                loose.Select(q => q.W).ToArray(),
            ];

            var segment = 0;
            for (var frame = first; frame <= last; frame++)
            {
                while (segment + 2 < keys.Count && frame >= keys[segment + 1].Frame) segment++;
                var v = channels.Select(c => keys.Count == 1 ? c[0] : Blend(keys, c, segment, frame, loop)).ToArray();
                var pose = Pose.At(skeleton, clip, frame);
                body.Reach(pose, leg, new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5]));
                pose.SetWorldRotation(leg.End, Quaternion.Normalize(new Quaternion(v[6], v[7], v[8], v[9])));
                // On the floor the foot stays flat; from 2 to 12 cm up it is let go to follow the shin.
                var lifted = Math.Clamp((v[2] - floor - 0.02f) / 0.1f, 0, 1);
                if (lifted > 0)
                    pose.Rotations[leg.End] = Quaternion.Slerp(pose.Rotations[leg.End],
                        Quaternion.Normalize(new Quaternion(v[10], v[11], v[12], v[13])), lifted);
                foreach (var bone in new[] { leg.Upper, leg.Lower, leg.End }) clip.SetRotation(bone, frame, pose.Rotations[bone]);
            }
        }
    }
}
