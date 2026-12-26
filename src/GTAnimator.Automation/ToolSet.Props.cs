using System.Numerics;
using System.Text.Json.Nodes;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>The tools for objects the ped holds or wears.</summary>
public sealed partial class ToolSet
{
    private const string AttachSchema = """
        {
          "type": "object",
          "properties": {
            "name": { "type": "string", "description": "Prop from list_props, or a .ydr / .ydr.xml file path. Leave out to move the prop that is already loaded." },
            "bone": { "type": "string", "description": "What it follows, e.g. right hand (default), left hand, chest, head." },
            "at": { "description": "Where the middle of the prop is on that frame: {from, right, left, up, down, forward, back} in meters, from = chest (default), pelvis, head, a bone name or \"right hand\"; or [x, y, z]. Without it the prop's own origin sits on the bone." },
            "axes": {
              "type": "object",
              "description": "Which way the prop's own axes point on that frame, e.g. {\"x\": \"forward\", \"z\": \"up\"}. Give two of them; default x = left, z = up (as the prop stands in the game).",
              "properties": { "x": {}, "y": {}, "z": {} },
              "additionalProperties": false
            },
            "frame": { "type": "integer", "description": "The frame on which `at` and `axes` are measured (default 0). Set the hand poses first." }
          },
          "required": [],
          "additionalProperties": false
        }
        """;

    private void DefineProps()
    {
        Define("list_props", "Lists objects in the game files that can be given to the ped. Text filter, e.g. \"tv flat\".",
            Schema(("query", "string", "Words that must all appear in the name.", false),
                ("limit", "integer", "Maximum names to return (default 50, at most 500).", false)),
            true, async a => Names(await _world.PropNames(), a));

        Define("attach_prop",
            "Gives the ped an object (a TV, a box, a phone) that then follows a bone. `render` shows it and `check_animation` reports when the fingers, hands, arms or body go into it: " +
            "move the hand or the prop until nothing is reported. " +
            "The answer has the prop's size along its own axes, so you can turn it with `axes`, and its offset from the bone. " +
            "Example, a flat TV carried under the right arm: {\"name\":\"prop_tv_flat_01\",\"bone\":\"right hand\",\"at\":{\"from\":\"chest\",\"right\":0.3},\"axes\":{\"x\":\"forward\",\"z\":\"up\"}}. " +
            "Attaching is not undone by `undo`.",
            (JsonObject)JsonNode.Parse(AttachSchema)!, false, AttachProp);

        Define("remove_prop", "Takes the object away.", Schema(), false, _ =>
        {
            _world.RemoveProp();
            return Task.FromResult<JsonNode>(new JsonObject { ["prop"] = null });
        });
    }

    private async Task<JsonNode> AttachProp(Args a)
    {
        var skeleton = RequireSkeleton();
        var body = new Body(skeleton);
        var frame = a.OptInt("frame") ?? 0;
        CheckFrame(frame);
        var boneName = a.OptStr("bone") ?? "right hand";
        var at = a.Node("at");
        var axes = a.Node("axes");

        // Everything that can be wrong is checked before the prop is swapped.
        var hand = boneName.Trim().ToLowerInvariant() switch
        {
            "right hand" => PropAttachment.HandBone(skeleton, true),
            "left hand" => PropAttachment.HandBone(skeleton, false),
            _ => -1,
        };
        var bone = hand >= 0 ? hand : BoneResolver.Resolve(skeleton, boneName);
        var turn = PropTurn(axes);
        var pose = Pose.Facing(skeleton, _world.Clip, frame, Pose.Heading(skeleton, _world.Clip));
        var middle = at is null ? (Vector3?)null : PropPoint(body, pose, at);

        if (a.OptStr("name") is { } name) await _world.LoadProp(name);
        var prop = _world.Prop ?? throw new ArgumentException("No prop is loaded: give a \"name\" (see list_props).");
        var (min, max) = prop.Bounds();

        var boneWorld = pose.World()[bone];
        var place = Matrix4x4.CreateFromQuaternion(turn);
        place.Translation = middle is { } point
            ? point - Vector3.Transform((min + max) / 2, turn)
            : boneWorld.Translation;
        if (at is null && axes is null) place = boneWorld;

        Matrix4x4.Invert(boneWorld, out var inverse);
        Matrix4x4.Decompose(place * inverse, out _, out var rotation, out var position);
        _world.AttachProp(new PropAttachment(skeleton.Bones[bone].Tag, position, Quaternion.Normalize(rotation)));

        var size = max - min;
        var centre = (min + max) / 2;
        return new JsonObject
        {
            ["prop"] = prop.Name,
            ["bone"] = skeleton.Bones[bone].Name,
            ["size_on_its_own_axes"] = new JsonObject
            {
                ["x"] = Args.Round(size.X), ["y"] = Args.Round(size.Y), ["z"] = Args.Round(size.Z),
            },
            ["middle_from_its_origin"] = Args.Vec(centre),
            ["offset_from_bone"] = new JsonObject
            {
                ["position"] = Args.Vec(position),
                ["rotation_degrees"] = Args.Vec(Angles.FromQuaternion(rotation)),
            },
        };
    }

    private static Vector3 PropPoint(Body body, Pose pose, JsonNode node)
    {
        if (node is JsonArray array) return Directions.Vector(array, "at");
        var values = node as JsonObject
            ?? throw new ArgumentException("\"at\" must be [x, y, z] or like {\"from\": \"chest\", \"right\": 0.3}.");
        var from = values["from"]?.GetValue<string>() ?? "chest";
        return pose.Position(BoneResolver.Resolve(body.Skeleton, from)) + Directions.Offset(values, "from");
    }

    /// <summary>The rotation that lays the prop's own axes along the asked directions.</summary>
    private static Quaternion PropTurn(JsonNode? node)
    {
        if (node is null) return Quaternion.Identity;
        var values = node as JsonObject
            ?? throw new ArgumentException("\"axes\" must be like {\"x\": \"forward\", \"z\": \"up\"}.");
        foreach (var (name, _) in values)
            if (name is not ("x" or "y" or "z"))
                throw new ArgumentException($"Unknown axis \"{name}\" in \"axes\". Use x, y, z.");

        var given = new[] { "x", "y", "z" }.Where(n => values[n] is not null)
            .ToDictionary(n => n, n => Directions.Parse(values[n]!, false, n));
        if (given.Count != 2) throw new ArgumentException("\"axes\" needs exactly two of x, y, z.");

        // The third axis follows from the two; the second is squared up against the first.
        var first = given.Keys.First();
        var one = Vector3.Normalize(given[first]);
        var second = given.Keys.Last();
        var two = given[second] - one * Vector3.Dot(given[second], one);
        if (two.LengthSquared() < 1e-4f) throw new ArgumentException("The two directions in \"axes\" are the same.");
        two = Vector3.Normalize(two);

        var x = first == "x" ? one : second == "x" ? two : Vector3.Zero;
        var y = first == "y" ? one : second == "y" ? two : Vector3.Zero;
        var z = first == "z" ? one : second == "z" ? two : Vector3.Zero;
        if (x == Vector3.Zero) x = Vector3.Cross(y, z);
        if (y == Vector3.Zero) y = Vector3.Cross(z, x);
        if (z == Vector3.Zero) z = Vector3.Cross(x, y);
        return Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            0, 0, 0, 1));
    }
}
