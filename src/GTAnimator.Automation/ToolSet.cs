using System.Numerics;
using System.Text.Json.Nodes;
using GTAnimator.Core;

namespace GTAnimator.Automation;

public sealed record ToolInfo(string Name, string Description, JsonObject InputSchema, bool ReadOnly);

/// <summary>
/// The operations an AI or script can run on the open animation. One set of tools serves the MCP server, the
/// running desktop app and tests, so they all behave identically.
/// </summary>
public sealed partial class ToolSet
{
    private const int HistoryLimit = 100;

    private readonly IWorld _world;
    private readonly Dictionary<string, (ToolInfo Info, Func<Args, Task<JsonNode>> Run)> _tools = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<AnimationClip> _undo = [], _redo = [];
    private AnimationClip? _known;

    public ToolSet(IWorld world)
    {
        _world = world;
        Define("status", "Shows what is open: mode (live app or headless), ped, animation, current frame and whether undo is possible. Call this first.",
            Schema(), true, _ => Task.FromResult<JsonNode>(Status()));

        Define("list_peds", "Lists ped models in the game files. Optional text filter, e.g. \"cop\" or \"freemode\".",
            Schema(("query", "string", "Words that must all appear in the name.", false),
                ("limit", "integer", "Maximum names to return (default 50, at most 500).", false)),
            true, async a => Names(await world.PedNames(), a));

        Define("list_animations", "Lists animation dictionaries in the game files (name without .ycd). Optional text filter, e.g. \"smoking male\".",
            Schema(("query", "string", "Words that must all appear in the name.", false),
                ("limit", "integer", "Maximum names to return (default 50, at most 500).", false)),
            true, async a => Names(await world.AnimationNames(), a));

        Define("load_ped", "Shows a ped model from the game. The current animation moves onto its skeleton.",
            Schema(("name", "string", "Ped model name from list_peds, e.g. \"a_m_y_business_01\".", true)),
            false, async a =>
            {
                await world.LoadPed(a.Str("name"));
                Reset();
                return Status();
            });

        Define("load_animation", "Opens an animation dictionary from the game (name without .ycd) or a .ycd / .ycd.xml file path, and the chosen clip (the first one that moves bones by default).",
            Schema(("dictionary", "string", "Dictionary name from list_animations, or a file path.", true),
                ("clip", "string", "Clip name inside the dictionary (see list_clips).", false)),
            false, async a =>
            {
                await world.LoadAnimation(a.Str("dictionary"), a.OptStr("clip"));
                world.RemoveProp();
                Reset();
                var result = Status();
                result["clips"] = new JsonArray(world.Clips.Take(200).Select(c => (JsonNode)c).ToArray());
                return result;
            });

        Define("list_clips", "Lists the clips inside the opened animation dictionary.", Schema(), true, _ =>
            Task.FromResult<JsonNode>(new JsonObject { ["clips"] = new JsonArray(_world.Clips.Select(c => (JsonNode)c).ToArray()) }));

        Define("new_animation", "Starts an empty animation on the current skeleton (the default ped skeleton when nothing is loaded). Use it to author from scratch.",
            Schema(("name", "string", "Animation name.", false),
                ("frames", "integer", "Length in frames (2-10000, default 60).", false),
                ("fps", "integer", "Frames per second (1-120, default 30).", false)),
            false, async a =>
            {
                var frames = a.OptInt("frames") ?? 60;
                var fps = a.OptInt("fps") ?? 30;
                if (frames is < 2 or > 10000) throw new ArgumentException("\"frames\" must be between 2 and 10000.");
                if (fps is < 1 or > 120) throw new ArgumentException("\"fps\" must be between 1 and 120.");
                await world.NewAnimation(a.OptStr("name") ?? "new_animation", frames, fps);
                world.RemoveProp();
                Reset();
                return Status();
            });

        Define("list_bones", "Lists skeleton bones. By default only the real skeleton (SKEL_*), not helper bones.",
            Schema(("query", "string", "Text the bone name must contain, e.g. \"arm\" or \"finger\".", false),
                ("include_helpers", "boolean", "Also list helper bones (IK_, PH_, MH_, RB_, facial).", false),
                ("only_animated", "boolean", "Only bones that have keys in the current animation.", false)),
            true, a => Task.FromResult(ListBones(a)));

        Define("get_bone", "Details of one bone at a frame: local rotation (Euler degrees), local position, world position and its local axes in world space. Accepts names like \"SKEL_R_UpperArm\" or \"right elbow\".",
            Schema(("bone", "string", "Bone name or description.", true), ("frame", "integer", "Frame (default: the current one).", false)),
            true, a => Task.FromResult<JsonNode>(GetBone(a)));

        Define("rotate_bone",
            "Turns a bone by an angle around an axis, on top of its current pose. This is the tool for \"rotate the arm 90 degrees\"; to make a whole movement use `animate`. " +
            "Positive angles are counter-clockwise looking at the origin from the axis tip (right-hand rule). Axes: x, y, z of the chosen space; in the world X points to the ped's left, Y to its back and Z up (a ped faces -Y), so in world space it is easier to say right, left, forward, back, up, down. " +
            "With only `frame` it changes that one frame; with `end_frame` it changes every frame in the range; `ramp` makes the turn grow smoothly from 0 to the full angle over the range; " +
            "`hold` keeps the full angle on all frames after the range. Use get_bone afterwards to check the result.",
            Schema(("bone", "string", "Bone name or description, e.g. \"right upper arm\".", true),
                ("axis", "string", "x, y or z (negative: -x); with space=world also right, left, forward, back, up, down as seen from the ped.", true),
                ("degrees", "number", "Angle in degrees.", true),
                ("space", "string", "local (the bone's own axes, default), parent or world.", false),
                ("frame", "integer", "First frame (default: the current frame).", false),
                ("end_frame", "integer", "Last frame of the range (default: same as frame).", false),
                ("ramp", "boolean", "Grow the turn linearly from 0 at frame to full at end_frame.", false),
                ("hold", "boolean", "Keep the full turn from end_frame to the end of the animation.", false)),
            false, a => Task.FromResult(RotateBone(a)));

        Define("set_bone_rotation", "Sets the absolute local rotation of a bone (Euler degrees, X then Y then Z, the same as the Properties panel) on one frame or a range.",
            Schema(("bone", "string", "Bone name or description.", true),
                ("x", "number", "Rotation around X in degrees.", true), ("y", "number", "Rotation around Y in degrees.", true),
                ("z", "number", "Rotation around Z in degrees.", true),
                ("frame", "integer", "First frame (default: the current frame).", false),
                ("end_frame", "integer", "Last frame of the range (default: same as frame).", false)),
            false, a => Task.FromResult(SetRotation(a)));

        Define("set_bone_position", "Sets the local position (relative to the parent bone) of a bone on one frame or a range. To move the whole ped use SKEL_ROOT: in GTA skeletons the spine does not hang on the pelvis, so moving the pelvis moves only the legs.",
            Schema(("bone", "string", "Bone name or description.", true),
                ("x", "number", "X position.", true), ("y", "number", "Y position.", true), ("z", "number", "Z position.", true),
                ("frame", "integer", "First frame (default: the current frame).", false),
                ("end_frame", "integer", "Last frame of the range (default: same as frame).", false)),
            false, a => Task.FromResult(SetPosition(a)));

        Define("remove_keys", "Deletes rotation keys of a bone (the bone returns to its rest pose or the neighbouring keys). Without frames it clears the whole track.",
            Schema(("bone", "string", "Bone name or description.", true),
                ("frame", "integer", "First frame (default: whole animation).", false),
                ("end_frame", "integer", "Last frame (default: same as frame, or the end).", false)),
            false, a => Task.FromResult(RemoveKeys(a)));

        Define("get_pose", "World positions of the main skeleton joints at a frame (no fingers or face unless `all`), to check where limbs ended up.",
            Schema(("frame", "integer", "Frame (default: the current one).", false),
                ("all", "boolean", "Include fingers and every SKEL_ bone.", false)),
            true, a => Task.FromResult(GetPose(a)));

        Define("seek", "Moves the playhead to a frame (visible in the app).",
            Schema(("frame", "integer", "Frame number.", true)), false, a =>
            {
                var frame = a.OptInt("frame") ?? throw new ArgumentException("Missing required argument \"frame\".");
                CheckFrame(frame);
                world.Seek(frame);
                return Task.FromResult<JsonNode>(Status());
            });

        Define("select_bone", "Selects a bone (highlighted in the app).",
            Schema(("bone", "string", "Bone name or description.", true)), false, a =>
            {
                world.Select(Bone(a.Str("bone")));
                return Task.FromResult<JsonNode>(Status());
            });

        Define("undo", "Reverts the last edit made through these tools.", Schema(), false, _ => Task.FromResult(Step(_undo, _redo, "undo")));
        Define("redo", "Re-applies an edit that was undone.", Schema(), false, _ => Task.FromResult(Step(_redo, _undo, "redo")));

        Define("save_project", "Saves the ped reference and every key to a project file that the app can open. The path must end with .gtanim.json.",
            Schema(("path", "string", "Absolute file path ending in .gtanim.json.", true)), false, a =>
            {
                var path = Project.CheckPath(a.Str("path"));
                Project.Save(world, path);
                return Task.FromResult<JsonNode>(new JsonObject { ["saved"] = path });
            });

        Define("load_project", "Opens a project file saved with save_project.",
            Schema(("path", "string", "Path to a .gtanim.json file.", true)), false, async a =>
            {
                await Project.Load(world, a.Str("path"));
                Reset();
                return Status();
            });

        DefineAuthoring();
    }

    public IEnumerable<ToolInfo> Tools => _tools.Values.Select(t => t.Info);

    public async Task<JsonNode> Call(string name, JsonObject? arguments)
    {
        if (!_tools.TryGetValue(name, out var tool))
            throw new ArgumentException($"Unknown tool \"{name}\". Available: {string.Join(", ", _tools.Keys)}.");

        await _gate.WaitAsync();
        try
        {
            Sync();
            return await tool.Run(new Args(arguments ?? new JsonObject()));
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Define(string name, string description, JsonObject schema, bool readOnly, Func<Args, Task<JsonNode>> run) =>
        _tools[name] = (new ToolInfo(name, description, schema, readOnly), run);

    private static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] properties)
    {
        var props = new JsonObject();
        foreach (var (name, type, description, _) in properties)
            props[name] = new JsonObject { ["type"] = type, ["description"] = description };
        var schema = new JsonObject { ["type"] = "object", ["properties"] = props };
        schema["required"] = new JsonArray(properties.Where(p => p.Required).Select(p => (JsonNode)p.Name).ToArray());
        schema["additionalProperties"] = false;
        return schema;
    }

    // ---- state -----------------------------------------------------------------------------------------------

    /// <summary>History belongs to one open animation; when the app swaps it, the old snapshots no longer fit.</summary>
    private void Sync()
    {
        if (ReferenceEquals(_known, _world.Clip)) return;
        _undo.Clear();
        _redo.Clear();
        _known = _world.Clip;
    }

    private void Reset()
    {
        _undo.Clear();
        _redo.Clear();
        _known = _world.Clip;
    }

    private void Edit(Action change)
    {
        var before = _world.Clip.Clone();
        try
        {
            change();
        }
        catch
        {
            _world.ReplaceClip(before);
            _known = _world.Clip;
            throw;
        }
        _undo.Add(before);
        if (_undo.Count > HistoryLimit) _undo.RemoveAt(0);
        _redo.Clear();
        _world.NotifyEdited();
    }

    private JsonNode Step(List<AnimationClip> from, List<AnimationClip> to, string verb)
    {
        if (from.Count == 0) throw new InvalidOperationException($"Nothing to {verb}.");
        var target = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(_world.Clip.Clone());
        _world.ReplaceClip(target);
        _known = _world.Clip;
        var result = Status();
        result[verb == "undo" ? "undone" : "redone"] = true;
        return result;
    }

    private JsonObject Status()
    {
        var clip = _world.Clip;
        var result = new JsonObject
        {
            ["mode"] = _world.Mode,
            ["ped"] = _world.PedName,
            ["source"] = _world.Source,
            ["skeleton_loaded"] = _world.Skeleton is not null,
            ["animation"] = new JsonObject
            {
                ["name"] = clip.Name,
                ["frames"] = clip.FrameCount,
                ["fps"] = clip.FramesPerSecond,
                ["seconds"] = Math.Round(clip.FrameCount / (double)clip.FramesPerSecond, 2),
                ["animated_bones"] = clip.AnimatedBones.Count(),
            },
            ["current_frame"] = _world.CurrentFrame,
            ["can_undo"] = _undo.Count > 0,
            ["can_redo"] = _redo.Count > 0,
        };
        if (_world.Skeleton is { } skeleton && _world.SelectedBone >= 0)
            result["selected_bone"] = skeleton.Bones[_world.SelectedBone].Name;
        return result;
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private Skeleton RequireSkeleton() => _world.Skeleton
        ?? throw new InvalidOperationException("No skeleton is loaded. Call load_animation, load_ped or new_animation first.");

    private int Bone(string query) => BoneResolver.Resolve(RequireSkeleton(), query);

    private void CheckFrame(int frame)
    {
        if (frame < 0 || frame >= _world.Clip.FrameCount)
            throw new ArgumentException($"Frame {frame} is outside the animation (valid: 0 to {_world.Clip.FrameCount - 1}).");
    }

    private (int Start, int End) Range(Args a, bool wholeByDefault = false)
    {
        var frame = a.OptInt("frame");
        var end = a.OptInt("end_frame");
        if (wholeByDefault && frame is null && end is null) return (0, _world.Clip.FrameCount - 1);
        var start = frame ?? _world.CurrentFrame;
        end ??= start;
        CheckFrame(start);
        CheckFrame(end.Value);
        if (end < start) throw new ArgumentException("\"end_frame\" must not be before \"frame\".");
        return (start, end.Value);
    }

    private static JsonNode Names(IReadOnlyList<string> all, Args a)
    {
        var words = (a.OptStr("query") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var limit = Math.Clamp(a.OptInt("limit") ?? 50, 1, 500);
        var matches = all.Where(n => words.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        return new JsonObject
        {
            ["total_matches"] = matches.Count,
            ["shown"] = Math.Min(limit, matches.Count),
            ["names"] = new JsonArray(matches.Take(limit).Select(n => (JsonNode)n).ToArray()),
        };
    }

    private static bool IsSkeletal(Bone bone) => bone.Name.StartsWith("SKEL_", StringComparison.OrdinalIgnoreCase);

    private JsonNode ListBones(Args a)
    {
        var skeleton = RequireSkeleton();
        var query = a.OptStr("query");
        var helpers = a.Bool("include_helpers", false);
        var animated = a.Bool("only_animated", false) ? _world.Clip.AnimatedBones.ToHashSet() : null;

        var bones = new JsonArray();
        for (var i = 0; i < skeleton.Bones.Count; i++)
        {
            var bone = skeleton.Bones[i];
            if (!helpers && !IsSkeletal(bone)) continue;
            if (query is not null && !bone.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (animated is not null && !animated.Contains(i)) continue;
            bones.Add(new JsonObject
            {
                ["index"] = i,
                ["name"] = bone.Name,
                ["parent"] = bone.Parent < 0 ? null : skeleton.Bones[bone.Parent].Name,
                ["keys"] = _world.Clip.KeyFrames(i).Count,
                ["rest_rotation_degrees"] = Args.Vec(Angles.FromQuaternion(bone.Rotation)),
            });
        }
        return new JsonObject { ["count"] = bones.Count, ["bones"] = bones };
    }

    private JsonNode GetBone(Args a)
    {
        var skeleton = RequireSkeleton();
        var bone = Bone(a.Str("bone"));
        var frame = a.OptInt("frame") ?? _world.CurrentFrame;
        CheckFrame(frame);

        var clip = _world.Clip;
        var world = skeleton.World(clip, frame);
        var (x, y, z) = Rig.WorldAxes(world[bone]);
        var info = skeleton.Bones[bone];
        return new JsonObject
        {
            ["name"] = info.Name,
            ["index"] = bone,
            ["tag"] = info.Tag,
            ["parent"] = info.Parent < 0 ? null : skeleton.Bones[info.Parent].Name,
            ["children"] = new JsonArray(Enumerable.Range(0, skeleton.Bones.Count)
                .Where(i => skeleton.Bones[i].Parent == bone && IsSkeletal(skeleton.Bones[i]))
                .Select(i => (JsonNode)skeleton.Bones[i].Name).ToArray()),
            ["frame"] = frame,
            ["keys"] = clip.KeyFrames(bone).Count,
            ["local_rotation_degrees"] = Args.Vec(Angles.FromQuaternion(Rig.LocalRotation(skeleton, clip, bone, frame))),
            ["local_position"] = Args.Vec(clip.Position(bone, frame) ?? info.Offset),
            ["world_position"] = Args.Vec(world[bone].Translation),
            ["local_axes_in_world"] = new JsonObject { ["x"] = Args.Vec(x), ["y"] = Args.Vec(y), ["z"] = Args.Vec(z) },
        };
    }

    private JsonNode RotateBone(Args a)
    {
        var skeleton = RequireSkeleton();
        var bone = Bone(a.Str("bone"));
        var degrees = (float)a.Num("degrees");
        var space = Rig.Space(a.OptStr("space"));
        var axis = Rig.Axis(a.Str("axis"), space);
        // World axes are the ped's own: in animations of the game it faces the other way than in the rest pose.
        if (space == RotationSpace.World) axis = Vector3.Transform(axis, Pose.Heading(RequireSkeleton(), _world.Clip));
        var (start, end) = Range(a);
        var ramp = a.Bool("ramp", false);
        var hold = a.Bool("hold", false);
        if (ramp && end == start)
            throw new ArgumentException("\"ramp\" needs a range: give both \"frame\" and a later \"end_frame\".");

        var clip = _world.Clip;
        Edit(() => Rig.Rotate(skeleton, clip, bone, axis, degrees, space, start, end, ramp, hold));

        var last = hold ? clip.FrameCount - 1 : end;
        // The turned joint itself stays in place; what moves is the end of the chain hanging on it.
        var tip = bone;
        while (Enumerable.Range(0, skeleton.Bones.Count).FirstOrDefault(
                   i => skeleton.Bones[i].Parent == tip && IsSkeletal(skeleton.Bones[i]), -1) is var next and >= 0 &&
               !skeleton.Bones[tip].Name.EndsWith("Hand", StringComparison.OrdinalIgnoreCase) &&
               !skeleton.Bones[tip].Name.EndsWith("Foot", StringComparison.OrdinalIgnoreCase))
            tip = next;
        return new JsonObject
        {
            ["bone"] = skeleton.Bones[bone].Name,
            ["rotated_degrees"] = degrees,
            ["axis"] = a.Str("axis"),
            ["space"] = space.ToString().ToLowerInvariant(),
            ["frames"] = new JsonObject { ["from"] = start, ["to"] = last, ["count"] = last - start + 1 },
            ["local_rotation_degrees_at_end"] = Args.Vec(Angles.FromQuaternion(Rig.LocalRotation(skeleton, clip, bone, last))),
            ["moved_joint"] = skeleton.Bones[tip].Name,
            ["moved_joint_position_at_end"] = Args.Vec(Rig.WorldPosition(skeleton, clip, tip, last)),
        };
    }

    private JsonNode SetRotation(Args a)
    {
        var skeleton = RequireSkeleton();
        var bone = Bone(a.Str("bone"));
        var rotation = Angles.ToQuaternion(new Vector3((float)a.Num("x"), (float)a.Num("y"), (float)a.Num("z")));
        var (start, end) = Range(a);
        var clip = _world.Clip;
        Edit(() =>
        {
            for (var frame = start; frame <= end; frame++) clip.SetRotation(bone, frame, rotation);
        });
        return new JsonObject
        {
            ["bone"] = skeleton.Bones[bone].Name,
            ["frames"] = new JsonObject { ["from"] = start, ["to"] = end },
            ["world_position"] = Args.Vec(Rig.WorldPosition(skeleton, clip, bone, end)),
        };
    }

    private JsonNode SetPosition(Args a)
    {
        var skeleton = RequireSkeleton();
        var bone = Bone(a.Str("bone"));
        var position = new Vector3((float)a.Num("x"), (float)a.Num("y"), (float)a.Num("z"));
        var (start, end) = Range(a);
        var clip = _world.Clip;
        Edit(() =>
        {
            for (var frame = start; frame <= end; frame++) clip.SetPosition(bone, frame, position);
        });
        return new JsonObject
        {
            ["bone"] = skeleton.Bones[bone].Name,
            ["frames"] = new JsonObject { ["from"] = start, ["to"] = end },
            ["world_position"] = Args.Vec(Rig.WorldPosition(skeleton, clip, bone, end)),
        };
    }

    private JsonNode RemoveKeys(Args a)
    {
        var skeleton = RequireSkeleton();
        var bone = Bone(a.Str("bone"));
        var (start, end) = Range(a, wholeByDefault: true);
        var clip = _world.Clip;
        var removed = 0;
        Edit(() =>
        {
            for (var frame = start; frame <= end; frame++)
            {
                if (!clip.HasKey(bone, frame)) continue;
                clip.RemoveKey(bone, frame);
                removed++;
            }
        });
        return new JsonObject { ["bone"] = skeleton.Bones[bone].Name, ["removed_keys"] = removed };
    }

    private JsonNode GetPose(Args a)
    {
        var skeleton = RequireSkeleton();
        var frame = a.OptInt("frame") ?? _world.CurrentFrame;
        CheckFrame(frame);
        var all = a.Bool("all", false);
        var world = Pose.Facing(skeleton, _world.Clip, frame, Pose.Heading(skeleton, _world.Clip)).World();
        var joints = new JsonObject();
        for (var i = 0; i < skeleton.Bones.Count; i++)
        {
            var bone = skeleton.Bones[i];
            if (!IsSkeletal(bone) || (!all && bone.Name.Contains("Finger", StringComparison.OrdinalIgnoreCase))) continue;
            joints[bone.Name] = Args.Vec(world[i].Translation);
        }
        return new JsonObject
        {
            ["frame"] = frame,
            ["units"] = "meters, as the ped sees it: X to its left, Y to its back, Z up",
            ["joints"] = joints,
            ["hands"] = Inspector.Hands(new Body(skeleton),
                Pose.Facing(skeleton, _world.Clip, frame, Pose.Heading(skeleton, _world.Clip))),
        };
    }
}
