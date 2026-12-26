using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>
/// Project file (.gtanim.json): the ped, where the animation came from and every key of the edited clip.
/// Bones are stored by tag, so a project loads on any skeleton that has those bones.
/// </summary>
public static class Project
{
    public const string Extension = ".gtanim.json";

    public static string CheckPath(string path)
    {
        if (!path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Project files must end with {Extension}.");
        return Path.GetFullPath(path);
    }

    public static void Save(IWorld world, string path)
    {
        path = CheckPath(path);
        var skeleton = world.Skeleton ?? throw new InvalidOperationException("Nothing to save: no skeleton is loaded.");
        var clip = world.Clip;

        var tracks = new JsonArray();
        foreach (var bone in clip.AnimatedBones)
        {
            var track = new JsonObject
            {
                ["tag"] = skeleton.Bones[bone].Tag,
                ["bone"] = skeleton.Bones[bone].Name,
                ["rotations"] = new JsonArray(clip.RotationKeys(bone).Select(k => (JsonNode)new JsonArray(
                    k.Key, k.Value.X, k.Value.Y, k.Value.Z, k.Value.W)).ToArray()),
                ["positions"] = new JsonArray(clip.PositionKeys(bone).Select(k => (JsonNode)new JsonArray(
                    k.Key, k.Value.X, k.Value.Y, k.Value.Z)).ToArray()),
            };
            tracks.Add(track);
        }

        var document = new JsonObject
        {
            ["format"] = "gtanimator-project",
            ["version"] = 1,
            ["ped"] = world.PedName,
            ["source"] = world.Source,
            ["clip"] = new JsonObject
            {
                ["name"] = clip.Name,
                ["frames"] = clip.FrameCount,
                ["fps"] = clip.FramesPerSecond,
                ["tracks"] = tracks,
            },
        };
        if (world.Prop is { } prop)
        {
            var entry = new JsonObject { ["name"] = prop.Source };
            if (world.Attachment is { } a)
            {
                entry["bone"] = a.BoneTag;
                entry["position"] = new JsonArray(a.Position.X, a.Position.Y, a.Position.Z);
                entry["rotation"] = new JsonArray(a.Rotation.X, a.Rotation.Y, a.Rotation.Z, a.Rotation.W);
            }
            document["prop"] = entry;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public static async Task Load(IWorld world, string path)
    {
        path = CheckPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException($"File not found: {path}");

        var root = JsonNode.Parse(File.ReadAllText(path))?.AsObject()
            ?? throw new InvalidDataException("The project file is empty.");
        if (root["format"]?.GetValue<string>() != "gtanimator-project")
            throw new InvalidDataException("This is not a GTAnimator project file.");
        var info = root["clip"]?.AsObject() ?? throw new InvalidDataException("The project has no clip.");

        var frames = info["frames"]!.GetValue<int>();
        var fps = info["fps"]!.GetValue<int>();
        var name = info["name"]?.GetValue<string>() ?? "";

        var ped = root["ped"]?.GetValue<string>();
        if (ped is not null && !ped.Equals(world.PedName, StringComparison.OrdinalIgnoreCase)) await world.LoadPed(ped);
        if (world.Skeleton is null) await world.NewAnimation(name, frames, fps);
        var skeleton = world.Skeleton!;

        var byTag = new Dictionary<ushort, int>();
        for (var i = 0; i < skeleton.Bones.Count; i++) byTag[skeleton.Bones[i].Tag] = i;

        var clip = new AnimationClip(name, frames, fps);
        var skipped = 0;
        foreach (var track in info["tracks"]!.AsArray())
        {
            if (!byTag.TryGetValue(track!["tag"]!.GetValue<ushort>(), out var bone))
            {
                skipped++;
                continue;
            }
            foreach (var key in track["rotations"]!.AsArray())
            {
                var k = key!.AsArray();
                clip.SetRotation(bone, k[0]!.GetValue<int>(),
                    new Quaternion(k[1]!.GetValue<float>(), k[2]!.GetValue<float>(), k[3]!.GetValue<float>(), k[4]!.GetValue<float>()));
            }
            foreach (var key in track["positions"]!.AsArray())
            {
                var k = key!.AsArray();
                clip.SetPosition(bone, k[0]!.GetValue<int>(),
                    new Vector3(k[1]!.GetValue<float>(), k[2]!.GetValue<float>(), k[3]!.GetValue<float>()));
            }
        }
        world.ReplaceClip(clip);
        // A project is the whole scene: the prop of whatever was open before does not stay.
        world.RemoveProp();
        if (root["prop"] is JsonObject prop) await LoadPropEntry(world, prop, path);
        if (skipped > 0)
            Console.Error.WriteLine($"Project {Path.GetFileName(path)}: {skipped} track(s) do not exist on this skeleton and were skipped.");
    }

    private static async Task LoadPropEntry(IWorld world, JsonObject entry, string project)
    {
        try
        {
            await world.LoadProp(entry["name"]!.GetValue<string>());
            if (entry["bone"] is null) return;
            float[] Numbers(string name) => entry[name]!.AsArray().Select(n => n!.GetValue<float>()).ToArray();
            var (p, r) = (Numbers("position"), Numbers("rotation"));
            world.AttachProp(new PropAttachment(entry["bone"]!.GetValue<ushort>(), new Vector3(p[0], p[1], p[2]),
                new Quaternion(r[0], r[1], r[2], r[3])));
        }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or InvalidOperationException)
        {
            // The animation is what matters; a prop file that moved away must not stop it from opening.
            Console.Error.WriteLine($"Project {Path.GetFileName(project)}: the prop could not be loaded: {e.Message}");
        }
    }
}
