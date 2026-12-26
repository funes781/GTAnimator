using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>The tools for making an animation: describe the ped, key poses, check the result and look at it.</summary>
public sealed partial class ToolSet
{
    /// <summary>A tool result field with this name holds a PNG picture (base64); the MCP server sends it as an image.</summary>
    public const string ImageField = "_image";

    private const int RenderLimit = 8;

    // Written out in both places instead of using $ref, which not every AI client understands.
    private const string HandSchema = """
        {
          "type": "object",
          "properties": {
            "to": { "description": "Where the wrist goes: {from, right, left, up, down, forward, back} in meters, from = shoulder (default), head, chest, pelvis, a bone name, here (current) or rest; or [x, y, z]." },
            "elbow": { "description": "Which way the elbow points, e.g. \"down out\" or \"down back\"." },
            "palm": { "description": "Which way the palm faces, e.g. \"forward\", \"in\", \"down\"; \"relaxed\" lets the wrist go." },
            "fingers": { "description": "Which way the fingers point, e.g. \"up\", \"forward\"." },
            "shape": { "type": "string", "enum": ["open", "relaxed", "fist", "point", "thumbs_up", "victory", "cup", "hook"] }
          },
          "additionalProperties": false
        }
        """;

    private const string FootSchema = """
        {
          "type": "object",
          "properties": {
            "to": { "description": "Where the ankle goes, like for a hand; from = hip (default), rest (its standing spot), here." },
            "knee": { "description": "Which way the knee points (default forward)." }
          },
          "additionalProperties": false
        }
        """;

    private const string AnimateSchema = """
        {
          "type": "object",
          "properties": {
            "keys": {
              "type": "array",
              "description": "Key poses. A later key only says what changes; everything else stays as in the key before.",
              "items": {
                "type": "object",
                "properties": {
                  "frame": { "type": "integer" },
                  "rest": { "type": "boolean", "description": "Start this pose from relaxed standing (arms hanging at the sides)." },
                  "easing": { "type": "string", "description": "How the motion arrives at this key." },
                  "right_hand": <hand>,
                  "left_hand": <hand>,
                  "right_foot": <foot>,
                  "left_foot": <foot>,
                  "bones": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "properties": {
                        "bone": { "type": "string", "description": "e.g. head, neck, chest, spine1, pelvis (carries the whole body: use it to crouch, jump, lie or hang), right clavicle, right foot (bend points the toes)." },
                        "bend": { "type": "number", "description": "Degrees from rest, positive bends forward." },
                        "lean": { "type": "number", "description": "Degrees from rest, positive leans to the ped's right." },
                        "twist": { "type": "number", "description": "Degrees from rest, positive turns to the ped's right." },
                        "turn": { "type": "object", "description": "{axis: up/forward/right/..., degrees} around a ped axis, from rest." },
                        "rotation": { "type": "array", "items": { "type": "number" }, "description": "Absolute local Euler degrees." },
                        "move": { "type": "object", "description": "Shift from rest in meters, e.g. {\"down\": 0.1} for the pelvis." }
                      },
                      "required": ["bone"]
                    }
                  }
                },
                "required": ["frame"]
              }
            },
            "easing": { "type": "string", "enum": ["smooth", "linear", "ease_in", "ease_out", "ease_in_out"], "description": "Default smooth: stops where a motion turns round, flows through the other keys, never overshoots." },
            "loop": { "type": "boolean", "description": "End on the pose of frame 0, so the animation repeats without a jump." },
            "plant_feet": { "type": "boolean", "description": "Keep feet on their spots (until a key moves them) while the pelvis or torso moves; use it for squats, bows, dancing, jumps. Leave it off for walking." },
            "clear": { "type": "boolean", "description": "Remove all existing keys first." },
            "only": { "type": "array", "items": { "type": "string" }, "description": "Change only these parts and keep the rest of the animation as it is, e.g. [\"right_arm\"] to put a carrying arm on a walk from the game, or to make an arm-only animation the player can walk with. Parts: right_arm, left_arm, arms, head, upper_body, legs, or a bone name (with everything below it)." }
          },
          "required": ["keys"],
          "additionalProperties": false
        }
        """;

    private const string RenderSchema = """
        {
          "type": "object",
          "properties": {
            "frames": { "type": "array", "items": { "type": "integer" }, "description": "Up to 8 frames (default: 6 spread over the animation)." },
            "views": { "type": "array", "items": { "type": "string", "enum": ["front", "three_quarter", "right", "left", "back", "top"] }, "description": "Default: front and right." },
            "focus": { "type": "string", "enum": ["body", "upper_body", "head", "right_hand", "left_hand"], "description": "What fills the picture (default body)." }
          },
          "required": [],
          "additionalProperties": false
        }
        """;

    private void DefineAuthoring()
    {
        DefineProps();
        Define("describe_ped",
            "Measurements of the loaded ped: where the joints are when it stands relaxed, floor level, arm and leg length. Call it before choosing targets for `animate`.",
            Schema(), true, _ => Task.FromResult<JsonNode>(DescribePed()));

        Define("animate",
            "The main tool for making animations. Give a few key poses (where the hands and feet are, which way the palms face, how the body bends) " +
            "and every frame between them is filled in smoothly, replacing whatever moved there before (use `clear` to start over). Joint angles are solved for you (inverse kinematics), so describe positions, not rotations. " +
            "Example, raising the right hand to wave: {\"clear\":true,\"loop\":true,\"keys\":[{\"frame\":0,\"rest\":true}," +
            "{\"frame\":20,\"right_hand\":{\"to\":{\"from\":\"shoulder\",\"right\":0.25,\"forward\":0.2,\"up\":0.15},\"elbow\":\"down out\",\"palm\":\"forward\",\"fingers\":\"up\",\"shape\":\"open\"}}," +
            "{\"frame\":28,\"right_hand\":{\"to\":{\"from\":\"shoulder\",\"right\":0.38,\"forward\":0.2,\"up\":0.12},\"fingers\":\"up out\"}}]}. " +
            "The answer lists where the hands ended up and any problems found; then look with `render`. One call is one undo step.",
            (JsonObject)JsonNode.Parse(AnimateSchema.Replace("<hand>", HandSchema).Replace("<foot>", FootSchema))!, false, a => Task.FromResult(Animate(a)));

        Define("check_animation",
            "Looks for faults: hands or arms going through the body, joints bending the wrong way, jerks, feet sliding or sinking, a loop that jumps.",
            Schema(), true, _ => Task.FromResult<JsonNode>(CheckAnimation()));

        Define("render",
            "Pictures of the animation: one row per view, one column per frame, frame numbers in the corner, left limbs green, right limbs red, a prop blue. " +
            "Use it to see whether the pose looks natural.",
            (JsonObject)JsonNode.Parse(RenderSchema)!, true, a => Task.FromResult(Render(a)));
    }

    private Body RequireBody() => new(RequireSkeleton());

    /// <summary>The loaded mesh, when it belongs to the current skeleton.</summary>
    private PedModel? Mesh() => _world.Model is { } model && ReferenceEquals(model.Skeleton, _world.Skeleton) ? model : null;

    private float FloorLevel(Skeleton skeleton) => Mesh() is { } model
        ? model.Meshes.SelectMany(m => m.Positions).Min(p => p.Z)
        : skeleton.World().Min(m => m.Translation.Z) - 0.03f;

    private JsonObject DescribePed()
    {
        var body = RequireBody();
        var rest = Pose.At(body.Skeleton);
        body.Stand(rest);
        var floor = FloorLevel(body.Skeleton);
        var joints = new JsonObject();
        foreach (var (label, bone) in new[]
                 {
                     ("pelvis", "SKEL_Pelvis"), ("chest", "SKEL_Spine3"), ("neck", "SKEL_Neck_1"), ("head", "SKEL_Head"),
                     ("right_shoulder", "SKEL_R_UpperArm"), ("right_elbow", "SKEL_R_Forearm"), ("right_hand", "SKEL_R_Hand"),
                     ("left_shoulder", "SKEL_L_UpperArm"), ("left_elbow", "SKEL_L_Forearm"), ("left_hand", "SKEL_L_Hand"),
                     ("right_hip", "SKEL_R_Thigh"), ("right_knee", "SKEL_R_Calf"), ("right_foot", "SKEL_R_Foot"),
                     ("left_hip", "SKEL_L_Thigh"), ("left_knee", "SKEL_L_Calf"), ("left_foot", "SKEL_L_Foot"),
                 })
        {
            if (body.Find(bone) is not (var index and >= 0)) continue;
            var p = rest.Position(index);
            joints[label] = new JsonObject
            {
                ["right"] = Args.Round(-p.X), ["forward"] = Args.Round(-p.Y), ["above_floor"] = Args.Round(p.Z - floor),
            };
        }

        var result = new JsonObject
        {
            ["ped"] = _world.PedName,
            ["mesh_loaded"] = Mesh() is not null,
            ["floor_z"] = Args.Round(floor),
            ["joints_standing"] = joints,
            ["units"] = "meters; right/forward are as seen from the ped",
            ["hand_shapes"] = new JsonArray(Body.ShapeNames.Select(n => (JsonNode)n).ToArray()),
        };
        if (body.Find("SKEL_R_Hand") >= 0) result["arm_reach"] = Args.Round(body.Length(body.Arm(true)));
        if (body.Find("SKEL_R_Foot") >= 0) result["leg_length"] = Args.Round(body.Length(body.Leg(true)));
        return result;
    }

    private JsonNode Animate(Args a)
    {
        var body = RequireBody();
        var node = a.Node("keys") ?? throw new ArgumentException("Missing required argument \"keys\".");
        // Some clients send nested values as a JSON string.
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            try
            {
                node = JsonNode.Parse(text)!;
            }
            catch (JsonException)
            {
                throw new ArgumentException("\"keys\" must be a list of key poses.");
            }
        }
        var keys = node as JsonArray ?? throw new ArgumentException("\"keys\" must be a list of key poses.");

        var clip = _world.Clip;
        (int First, int Last, List<string> Notes) done = default;
        var only = List(a, "only") is { } parts
            ? Animator.Parts(body, parts.Select(p => p?.GetValue<string>() ?? ""))
            : null;
        Edit(() =>
        {
            if (a.Bool("clear", false))
                foreach (var bone in clip.AnimatedBones.Where(b => only?.Contains(b) != false).ToList())
                foreach (var frame in clip.KeyFrames(bone).ToList())
                    clip.RemoveKey(bone, frame);
            done = Animator.Run(body, clip, keys, a.OptStr("easing") ?? "smooth", a.Bool("loop", false), a.Bool("plant_feet", false), only);
        });
        var heading = Pose.Heading(body.Skeleton, clip);

        var poses = new JsonArray();
        foreach (var frame in keys.Select(k => (int)Directions.Number(k!["frame"], "frame")).Order().Take(20))
            poses.Add(new JsonObject { ["frame"] = frame, ["hands"] = Inspector.Hands(body, Pose.Facing(body.Skeleton, clip, frame, heading)) });

        var result = CheckAnimation();
        result["frames_written"] = new JsonObject { ["from"] = done.First, ["to"] = done.Last };
        result["notes"] = new JsonArray((done.Notes ?? []).Select(n => (JsonNode)n).ToArray());
        result["keys"] = poses;
        return result;
    }

    private JsonObject CheckAnimation()
    {
        var body = RequireBody();
        var clip = _world.Clip;
        var problems = Inspector.Check(body, clip, 0, clip.FrameCount - 1, _world.Prop, PropPlacement(body.Skeleton), Mesh());
        var gap = Inspector.LoopGap(body.Skeleton, clip);
        return new JsonObject
        {
            ["problems"] = new JsonArray(problems.Select(p => (JsonNode)p).ToArray()),
            ["loops_cleanly"] = gap < 0.02f,
            ["loop_gap_cm"] = Math.Round(gap * 100, 1),
        };
    }

    private JsonNode Render(Args a)
    {
        var skeleton = RequireSkeleton();
        var clip = _world.Clip;

        var frames = List(a, "frames")?.Select(n => (int)Directions.Number(n, "frames")).ToList()
            ?? Enumerable.Range(0, 6).Select(i => (int)Math.Round(i * (clip.FrameCount - 1) / 5.0)).Distinct().ToList();
        if (frames.Count is 0 or > RenderLimit) throw new ArgumentException($"Give 1 to {RenderLimit} frames.");
        foreach (var frame in frames) CheckFrame(frame);

        var views = List(a, "views")?.Select(n => n?.GetValue<string>().ToLowerInvariant() ?? "").ToList() ?? ["front", "right"];
        if (views.Count is 0 or > 3) throw new ArgumentException("Give 1 to 3 views.");
        foreach (var view in views)
            if (!Snapshot.Views.Contains(view))
                throw new ArgumentException($"Unknown view \"{view}\". Use: {string.Join(", ", Snapshot.Views)}.");

        var floor = FloorLevel(skeleton);
        var focus = a.OptStr("focus") ?? "body";
        var body = new Body(skeleton);
        int At(string bone) => body.Find(bone) is var index and >= 0
            ? index
            : throw new InvalidOperationException($"This skeleton has no bone {bone}.");

        var root = body.Find("SKEL_Pelvis") is var pelvis and >= 0 ? pelvis : 0;
        // The whole-body picture also has to hold a jump or a ped hanging high up, without moving between frames.
        var heights = frames.SelectMany(f => skeleton.World(clip, f).Select(m => m.Translation.Z)).ToList();
        var bottom = Math.Min(floor, heights.Min() - 0.15f);
        var top = Math.Max(floor + 2.1f, heights.Max() + 0.25f);
        var (width, height, meters, centre) = focus switch
        {
            "body" => (300, 440, top - bottom + 0.2f, (Func<Matrix4x4[], Vector3>)(pose =>
                new Vector3(pose[root].Translation.X, pose[root].Translation.Y, (top + bottom) / 2))),
            "upper_body" => (340, 340, 1.2f, Follow(At("SKEL_Spine3"), 0.08f)),
            "head" => (340, 340, 0.55f, Follow(At("SKEL_Head"), 0.07f)),
            "right_hand" => (340, 340, 0.4f, Follow(At("SKEL_R_Hand"), 0)),
            "left_hand" => (340, 340, 0.4f, Follow(At("SKEL_L_Hand"), 0)),
            _ => throw new ArgumentException($"Unknown focus \"{focus}\". Use body, upper_body, head, right_hand or left_hand."),
        };

        var png = Snapshot.Sheet(skeleton, Mesh(), clip, frames, views, width, height, centre, meters, floor,
            _world.Prop, PropPlacement(skeleton));
        var result = new JsonObject
        {
            ["rows"] = new JsonArray(views.Select(v => (JsonNode)v).ToArray()),
            ["columns_frames"] = new JsonArray(frames.Select(f => (JsonNode)f).ToArray()),
            [ImageField] = Convert.ToBase64String(png),
        };
        if (Mesh() is null) result["note"] = "No mesh is loaded, so this is a stick figure; call load_ped to see the body.";
        return result;

        static Func<Matrix4x4[], Vector3> Follow(int bone, float above) =>
            pose => pose[bone].Translation + new Vector3(0, 0, above);
    }

    /// <summary>Where the prop is for a pose of the skeleton; null without a prop.</summary>
    private Func<Matrix4x4[], Matrix4x4>? PropPlacement(Skeleton skeleton)
    {
        if (_world.Prop is null) return null;
        var attachment = _world.Attachment;
        var bone = PropAttachment.HandBone(skeleton, true);
        if (attachment is not null)
            for (var i = 0; i < skeleton.Bones.Count; i++)
                if (skeleton.Bones[i].Tag == attachment.BoneTag)
                    bone = i;
        bone = Math.Max(bone, 0);
        return pose => attachment?.On(pose[bone]) ?? pose[bone];
    }

    private static JsonArray? List(Args a, string name)
    {
        var node = a.Node(name);
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            node = text.TrimStart().StartsWith('[') ? JsonNode.Parse(text) : new JsonArray((JsonNode)text);
        return node switch
        {
            null => null,
            JsonArray array => array,
            _ => throw new ArgumentException($"\"{name}\" must be a list."),
        };
    }
}
