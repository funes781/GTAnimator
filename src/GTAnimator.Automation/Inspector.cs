using System.Numerics;
using System.Text.Json.Nodes;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>Looks for what makes an animation look wrong, so it can be fixed without seeing it.</summary>
internal static class Inspector
{
    // Rough thickness of the body (meters), for a ped of normal build.
    private const float HeadRadius = 0.095f, TorsoRadius = 0.11f, ThighRadius = 0.065f, ProbeRadius = 0.025f, Tolerance = 0.025f;

    private sealed record Capsule(string Part, Vector3 From, Vector3 To, float Radius);

    private sealed class Finding(string text)
    {
        public string Text { get; } = text;
        public List<int> Frames { get; } = [];
        public float Worst;
    }

    /// <summary>Problems as sentences with frame ranges; empty when nothing was found.</summary>
    public static List<string> Check(Body body, AnimationClip clip, int first, int last,
        PropModel? prop = null, Func<Matrix4x4[], Matrix4x4>? propPlace = null, PedModel? mesh = null)
    {
        var skeleton = body.Skeleton;
        var findings = new Dictionary<string, Finding>();
        void Report(string id, string text, int frame, float amount)
        {
            if (!findings.TryGetValue(id, out var finding)) findings[id] = finding = new Finding(text);
            if (finding.Frames.Count == 0 || finding.Frames[^1] != frame) finding.Frames.Add(frame);
            finding.Worst = Math.Max(finding.Worst, amount);
        }

        var rest = Pose.At(skeleton);
        // What already touches when just standing (hands next to the thighs) is not a fault.
        var stand = rest.Clone();
        body.Stand(stand);
        var atRest = Overlaps(body, rest).Concat(Overlaps(body, stand)).GroupBy(o => o.Id)
            .ToDictionary(g => g.Key, g => g.Max(o => o.Depth));
        var joints = Enumerable.Range(0, skeleton.Bones.Count)
            .Where(i => skeleton.Bones[i].Name.StartsWith("SKEL_", StringComparison.OrdinalIgnoreCase)).ToArray();
        var arms = new[] { true, false }.Where(right => body.Find($"SKEL_{(right ? "R" : "L")}_Hand") >= 0).ToArray();
        var legs = new[] { true, false }.Where(right => body.Find($"SKEL_{(right ? "R" : "L")}_Foot") >= 0).ToArray();

        // With the mesh the visible skin is tested against the prop; without it only a rough body.
        var skin = prop is not null && mesh is not null ? new Skin(mesh) : null;
        var shell = prop is null || skin is not null ? [] : Shell(prop);
        var box = prop?.Bounds() ?? default;
        // The lowest a foot joint stands; anything else below that minus the sole is in the floor.
        var ground = legs.Length == 0 ? float.MinValue : legs.Min(right => rest.Position(body.Leg(right).End).Z) - 0.09f;

        var heading = Pose.Heading(skeleton, clip);
        Vector3[]? before = null;
        for (var frame = first; frame <= last; frame++)
        {
            var pose = Pose.Facing(skeleton, clip, frame, heading);
            var world = pose.World();
            var positions = world.Select(m => m.Translation).ToArray();

            foreach (var overlap in Overlaps(body, pose))
            {
                var extra = overlap.Depth - atRest.GetValueOrDefault(overlap.Id);
                if (overlap.Depth > Tolerance && extra > Tolerance)
                    Report(overlap.Id, $"The {overlap.Limb} goes into the {overlap.Part}", frame, extra * 100);
            }

            foreach (var (part, name) in new[] { ("head", "SKEL_Head"), ("pelvis", "SKEL_Pelvis"), ("right hand", "SKEL_R_Hand"), ("left hand", "SKEL_L_Hand") })
                if (body.Find(name) is var low and >= 0 && positions[low].Z < ground)
                    Report("under" + part, $"The {part} goes through the floor", frame, (ground - positions[low].Z) * 100);

            if (skin is not null && propPlace is not null)
                foreach (var (part, depth) in skin.Inside(world, propPlace(world), box.Min, box.Max))
                {
                    var fingers = part.EndsWith("fingers", StringComparison.Ordinal);
                    // The upper arm squeezes what is held under it, so it may sink in a little.
                    if (depth > (fingers ? 0.012f : part.EndsWith("upper arm", StringComparison.Ordinal) ? 0.03f : 0.015f))
                        Report("prop" + part, $"The {part} {(fingers || part == "legs" ? "go" : "goes")} into the prop",
                            frame, depth * 100);
                }

            if (shell.Count > 0 && propPlace is not null)
            {
                var place = propPlace(world);
                var points = shell.Select(p => Vector3.Transform(p, place)).ToList();
                // Arms are meant to touch what they hold, so only the body itself counts.
                foreach (var part in Capsules(body, pose).GroupBy(c => c.Part))
                {
                    var depth = points.Max(p => part.Max(c => c.Radius - Distance(p, c.From, c.To)));
                    if (depth > 0.035f) Report("prop" + part.Key, $"The prop goes into the {part.Key}", frame, depth * 100);
                }
            }

            if (prop is not null && propPlace is not null)
            {
                var place = propPlace(world);
                var under = ground - Corners(box.Min, box.Max).Min(p => Vector3.Transform(p, place).Z);
                if (under > 0.02f) Report("propfloor", "The prop goes through the floor", frame, under * 100);
            }

            foreach (var right in arms)
            {
                var arm = body.Arm(right);
                var bent = body.Flexion(pose, arm);
                if (bent < -12) Report(arm.Name + "back", $"The {arm.Name} elbow bends the wrong way", frame, -bent);
                if (bent > 158) Report(arm.Name + "fold", $"The {arm.Name} elbow is folded tighter than a real one can", frame, bent);
                if (!body.HasHand(right)) continue;
                var (fingers, _) = body.Hand(pose, right);
                var wrist = Body.Degrees(fingers, positions[arm.End] - positions[arm.Lower]);
                if (wrist > 85) Report(arm.Name + "wrist", $"The {(right ? "right" : "left")} wrist is bent too far", frame, wrist);
            }

            foreach (var right in legs)
            {
                var leg = body.Leg(right);
                var bent = body.Flexion(pose, leg);
                if (bent < -12) Report(leg.Name + "back", $"The {leg.Name} knee bends the wrong way", frame, -bent);
                var side = right ? "right" : "left";
                var sunk = rest.Position(leg.End).Z - positions[leg.End].Z;
                if (sunk > 0.04f) Report(leg.Name + "floor", $"The {side} foot goes through the floor", frame, sunk * 100);
                if (before is not null && sunk > -0.02f)
                {
                    var moved = positions[leg.End] - before[leg.End];
                    var slide = new Vector2(moved.X, moved.Y).Length();
                    // In a walk on the spot the standing foot slides straight back while the other one steps
                    // or is in the air: that is meant, the game moves the ped forward.
                    var walking = moved.Y > 0 && MathF.Abs(moved.X) < moved.Y * 0.3f && legs.Where(o => o != right).Any(o =>
                    {
                        var other = body.Leg(o).End;
                        return positions[other].Z - rest.Position(other).Z > 0.01f || MathF.Abs(positions[other].Y - before[other].Y) > 0.01f;
                    });
                    if (slide > 0.02f && !walking) Report(leg.Name + "slide", $"The {side} foot slides on the floor (plant_feet keeps feet still)", frame, slide * 100);
                }
            }

            if (before is not null)
                // Fingers and toes only ride along with hands and feet, which are checked.
                foreach (var joint in joints.Where(j => !IsDigit(skeleton.Bones[j].Name)))
                {
                    var speed = Vector3.Distance(positions[joint], before[joint]) * clip.FramesPerSecond;
                    // A thrown arm or a kick really does reach several meters per second.
                    if (speed > 9) Report("fast" + joint, $"{skeleton.Bones[joint].Name} moves too fast (a jerk)", frame, speed);
                }
            before = positions;
        }

        return findings.Select(f => $"{f.Value.Text}: frames {Ranges(f.Value.Frames)}{Unit(f.Key, f.Value.Worst)}").ToList();
    }

    private static bool IsDigit(string bone) => bone.Contains("Finger", StringComparison.OrdinalIgnoreCase) ||
                                                bone.Contains("Toe", StringComparison.OrdinalIgnoreCase);

    /// <summary>How far the last pose is from the first (meters): 0 for a clean loop.</summary>
    public static float LoopGap(Skeleton skeleton, AnimationClip clip)
    {
        var a = skeleton.World(clip, 0);
        var b = skeleton.World(clip, clip.FrameCount - 1);
        return a.Select((m, i) => Vector3.Distance(m.Translation, b[i].Translation)).Max();
    }

    private static string Unit(string id, float worst) =>
        id.StartsWith("fast", StringComparison.Ordinal) ? $" (up to {worst:0.0} m/s)"
        : id.EndsWith("back", StringComparison.Ordinal) || id.EndsWith("fold", StringComparison.Ordinal) ||
          id.EndsWith("wrist", StringComparison.Ordinal) ? $" (up to {worst:0} degrees)"
        : $" (up to {worst:0} cm)";

    private static string Ranges(List<int> frames)
    {
        var parts = new List<string>();
        for (var i = 0; i < frames.Count; i++)
        {
            var from = frames[i];
            while (i + 1 < frames.Count && frames[i + 1] == frames[i] + 1) i++;
            parts.Add(from == frames[i] ? $"{from}" : $"{from}-{frames[i]}");
        }
        return parts.Count > 6 ? string.Join(", ", parts.Take(6)) + ", ..." : string.Join(", ", parts);
    }

    private static IEnumerable<Vector3> Corners(Vector3 min, Vector3 max) => Enumerable.Range(0, 8).Select(i =>
        new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z));

    /// <summary>The ped's mesh posed frame by frame, to see which parts of it are inside a box.</summary>
    private sealed class Skin
    {
        private readonly PedModel _model;
        private readonly Matrix4x4[] _unbind;
        private readonly string[] _parts;
        private readonly Vector3[][] _positions, _normals;

        public Skin(PedModel model)
        {
            _model = model;
            var skeleton = model.Skeleton;
            _unbind = skeleton.World().Select(m => Matrix4x4.Invert(m, out var inverse) ? inverse : Matrix4x4.Identity).ToArray();
            _parts = Enumerable.Range(0, skeleton.Bones.Count).Select(i => Part(skeleton.Bones[i].Name)).ToArray();
            _positions = model.Meshes.Select(m => new Vector3[m.Positions.Length]).ToArray();
            _normals = model.Meshes.Select(m => new Vector3[m.Positions.Length]).ToArray();
        }

        private static string Part(string bone)
        {
            bool Has(string text) => bone.Contains(text, StringComparison.OrdinalIgnoreCase);
            var side = Has("_L_") ? "left " : Has("_R_") ? "right " : "";
            return Has("Finger") ? side + "fingers"
                : Has("Hand") ? side + "hand"
                : Has("Forearm") || Has("Elbow") ? side + "forearm"
                : Has("Arm") ? side + "upper arm"
                : Has("Thigh") || Has("Calf") || Has("Foot") || Has("Toe") || Has("Knee") ? "legs"
                : Has("Head") || Has("Neck") || bone.StartsWith("FB_", StringComparison.OrdinalIgnoreCase) ? "head"
                : "torso";
        }

        /// <summary>How deep (meters) each part reaches into the box of a prop placed in the world.</summary>
        public Dictionary<string, float> Inside(Matrix4x4[] world, Matrix4x4 place, Vector3 min, Vector3 max)
        {
            var bones = new Matrix4x4[world.Length];
            for (var i = 0; i < world.Length; i++) bones[i] = _unbind[i] * world[i];
            var depths = new Dictionary<string, float>();
            if (!Matrix4x4.Invert(place, out var toProp)) return depths;

            for (var m = 0; m < _model.Meshes.Count; m++)
            {
                var mesh = _model.Meshes[m];
                mesh.Skin(bones, _positions[m], _normals[m]);
                for (var v = 0; v < _positions[m].Length; v++)
                {
                    var p = Vector3.Transform(_positions[m][v], toProp);
                    var depth = MathF.Min(
                        MathF.Min(MathF.Min(p.X - min.X, max.X - p.X), MathF.Min(p.Y - min.Y, max.Y - p.Y)),
                        MathF.Min(p.Z - min.Z, max.Z - p.Z));
                    if (depth <= 0) continue;
                    var best = v * 4;
                    for (var i = best + 1; i < v * 4 + 4; i++)
                        if (mesh.Weights[i] > mesh.Weights[best]) best = i;
                    var part = _parts[mesh.Bones[best]];
                    depths[part] = Math.Max(depths.GetValueOrDefault(part), depth);
                }
            }
            return depths;
        }
    }

    /// <summary>Points over the faces of the prop's bounding box, in its own space.</summary>
    private static List<Vector3> Shell(PropModel prop)
    {
        const int steps = 6;
        var (min, max) = prop.Bounds();
        var points = new List<Vector3>();
        for (var x = 0; x <= steps; x++)
        for (var y = 0; y <= steps; y++)
        for (var z = 0; z <= steps; z++)
            if (x is 0 or steps || y is 0 or steps || z is 0 or steps)
                points.Add(min + (max - min) * new Vector3(x, y, z) / steps);
        return points;
    }

    /// <summary>The body as a few thick lines: torso, head and thighs.</summary>
    private static List<Capsule> Capsules(Body body, Pose pose)
    {
        var world = pose.World();
        Vector3? At(string name) => body.Find(name) is var bone and >= 0 ? world[bone].Translation : null;

        var capsules = new List<Capsule>();
        void Add(string part, string from, string to, float radius)
        {
            if (At(from) is { } a && At(to) is { } b) capsules.Add(new Capsule(part, a, b, radius));
        }

        Add("torso", "SKEL_Pelvis", "SKEL_Spine2", TorsoRadius);
        Add("torso", "SKEL_Spine2", "SKEL_Neck_1", TorsoRadius);
        Add("right thigh", "SKEL_R_Thigh", "SKEL_R_Calf", ThighRadius);
        Add("left thigh", "SKEL_L_Thigh", "SKEL_L_Calf", ThighRadius);
        if (body.Find("SKEL_Head") is var head and >= 0)
        {
            // The head bone sits at the base of the skull; the middle of the head is a little above it.
            var rest = Pose.At(body.Skeleton).WorldRotation(head);
            var up = Vector3.Transform(Vector3.Transform(Vector3.UnitZ, Quaternion.Inverse(rest)), pose.WorldRotation(head));
            var centre = world[head].Translation + up * 0.07f;
            capsules.Add(new Capsule("head", centre, centre, HeadRadius));
        }
        return capsules;
    }

    /// <summary>Where the forearms and hands are inside the head, torso or thighs, and by how much.</summary>
    private static IEnumerable<(string Id, string Limb, string Part, float Depth)> Overlaps(Body body, Pose pose)
    {
        var world = pose.World();
        Vector3? At(string name) => body.Find(name) is var bone and >= 0 ? world[bone].Translation : null;
        var capsules = Capsules(body, pose);

        foreach (var (side, name) in new[] { ("R", "right"), ("L", "left") })
        {
            var probes = new List<Vector3>();
            if (At($"SKEL_{side}_Forearm") is { } elbow && At($"SKEL_{side}_Hand") is { } hand)
            {
                probes.Add(Vector3.Lerp(elbow, hand, 0.35f));
                probes.Add(Vector3.Lerp(elbow, hand, 0.7f));
                probes.Add(hand);
            }
            foreach (var finger in new[] { "02", "12", "22", "42" })
                if (At($"SKEL_{side}_Finger{finger}") is { } tip) probes.Add(tip);
            if (probes.Count == 0) continue;

            foreach (var part in capsules.GroupBy(c => c.Part))
            {
                var depth = probes.Max(p => part.Max(c => c.Radius + ProbeRadius - Distance(p, c.From, c.To)));
                if (depth > 0) yield return ($"{side}{part.Key}", $"{name} arm", part.Key, depth);
            }
        }
    }

    private static float Distance(Vector3 point, Vector3 from, Vector3 to)
    {
        var line = to - from;
        var t = line.LengthSquared() > 1e-8f ? Math.Clamp(Vector3.Dot(point - from, line) / line.LengthSquared(), 0, 1) : 0;
        return Vector3.Distance(point, from + line * t);
    }

    /// <summary>Where the hands point and the head looks, for a single frame.</summary>
    public static JsonObject Hands(Body body, Pose pose)
    {
        var result = new JsonObject();
        foreach (var (right, name) in new[] { (true, "right"), (false, "left") })
        {
            if (!body.HasHand(right)) continue;
            var (fingers, palm) = body.Hand(pose, right);
            var arm = body.Arm(right);
            result[name] = new JsonObject
            {
                ["position"] = Args.Vec(pose.Position(arm.End)),
                ["palm_faces"] = Directions.Describe(palm),
                ["fingers_point"] = Directions.Describe(fingers),
                ["elbow_bend_degrees"] = Math.Round(body.Flexion(pose, arm)),
            };
        }
        return result;
    }
}
