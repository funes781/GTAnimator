using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>
/// Finds a bone from what a person (or an AI) would say: "SKEL_R_UpperArm", "right upper arm", "left elbow",
/// "r hand", "left index 1", a bone tag or "#69" (index).
/// </summary>
public static class BoneResolver
{
    // Words people use -> the name part of the skeleton bone (after the side).
    private static readonly Dictionary<string, string> Parts = new()
    {
        ["upperarm"] = "upperarm", ["arm"] = "upperarm", ["shoulder"] = "upperarm", ["bicep"] = "upperarm",
        ["forearm"] = "forearm", ["lowerarm"] = "forearm", ["elbow"] = "forearm",
        ["hand"] = "hand", ["wrist"] = "hand",
        ["clavicle"] = "clavicle", ["collarbone"] = "clavicle",
        ["thigh"] = "thigh", ["upperleg"] = "thigh", ["leg"] = "thigh", ["hip"] = "thigh",
        ["calf"] = "calf", ["shin"] = "calf", ["lowerleg"] = "calf", ["knee"] = "calf",
        ["foot"] = "foot", ["ankle"] = "foot",
        ["toe"] = "toe0", ["toes"] = "toe0",
    };

    // Single bones without a side.
    private static readonly Dictionary<string, string> Single = new()
    {
        ["head"] = "head", ["neck"] = "neck1", ["pelvis"] = "pelvis", ["hips"] = "pelvis", ["root"] = "root",
        ["spine"] = "spine0", ["spine0"] = "spine0", ["spine1"] = "spine1", ["spine2"] = "spine2", ["spine3"] = "spine3",
        ["torso"] = "spine2", ["chest"] = "spine3", ["abdomen"] = "spine1", ["belly"] = "spine0",
    };

    private static readonly string[] Fingers = ["thumb", "index", "middle", "ring", "pinky"];

    public static int Resolve(Skeleton skeleton, string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        query = query.Trim();
        var bones = skeleton.Bones;

        if (query.StartsWith('#') && int.TryParse(query[1..], out var index))
            return index >= 0 && index < bones.Count ? index : throw new ArgumentException($"No bone with index {index}.");

        var exact = Find(bones, b => b.Name.Equals(query, StringComparison.OrdinalIgnoreCase));
        if (exact.Count == 1) return exact[0];

        if (ushort.TryParse(query, out var tag))
        {
            var byTag = Find(bones, b => b.Tag == tag);
            if (byTag.Count == 1) return byTag[0];
        }

        var wanted = Normalize(query);
        var normalized = Find(bones, b => Normalize(b.Name) == wanted);
        if (normalized.Count == 1) return normalized[0];

        var guess = Interpret(query);
        if (guess is not null)
        {
            var hits = Find(bones, b => Normalize(b.Name) == guess);
            if (hits.Count == 1) return hits[0];
        }

        // Last resort: a unique substring, preferring real skeleton bones over helpers.
        var partial = Find(bones, b => Normalize(b.Name).Contains(wanted, StringComparison.Ordinal));
        var skeletal = partial.Where(i => bones[i].Name.StartsWith("SKEL_", StringComparison.OrdinalIgnoreCase)).ToList();
        if (skeletal.Count == 1) return skeletal[0];
        if (partial.Count == 1) return partial[0];

        var options = (skeletal.Count > 0 ? skeletal : partial).Take(8).Select(i => bones[i].Name).ToList();
        throw new ArgumentException(options.Count == 0
            ? $"No bone matches \"{query}\". Use list_bones to see the names."
            : $"\"{query}\" is ambiguous. Did you mean: {string.Join(", ", options)}?");
    }

    /// <summary>Turns "left index 2" or "right elbow" into a normalized bone name such as "lfinger21".</summary>
    private static string? Interpret(string query)
    {
        var words = query.ToLowerInvariant().Replace('_', ' ').Replace('-', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        string? side = null;
        foreach (var word in words.ToList())
        {
            if (word is "right" or "r") side = "r";
            else if (word is "left" or "l") side = "l";
            else continue;
            words.Remove(word);
        }
        words.RemoveAll(w => w is "skel" or "bone" or "the");

        var joined = string.Concat(words);
        if (Single.TryGetValue(joined, out var single)) return single;
        if (side is null) return null;

        if (Parts.TryGetValue(joined, out var part)) return side + part;

        // "index 2", "thumb", "ring 1": finger number and joint (0 = the base joint).
        var name = words.Count > 0 ? words[0] : "";
        var finger = Array.IndexOf(Fingers, name);
        if (finger < 0) return null;
        var joint = words.Count > 1 && int.TryParse(words[1], out var j) ? j : 0;
        return $"{side}finger{finger}{joint}";
    }

    private static List<int> Find(IReadOnlyList<Bone> bones, Func<Bone, bool> match) =>
        Enumerable.Range(0, bones.Count).Where(i => match(bones[i])).ToList();

    /// <summary>"SKEL_R_UpperArm" -> "rupperarm".</summary>
    private static string Normalize(string name)
    {
        var text = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return text.StartsWith("skel", StringComparison.Ordinal) ? text[4..] : text;
    }
}
