using System.Numerics;
using System.Text.Json.Nodes;

namespace GTAnimator.Automation;

/// <summary>
/// Directions and distances as seen from the ped, so nobody has to remember that in the model's world a ped
/// faces -Y and its right is -X.
/// </summary>
internal static class Directions
{
    public static readonly Vector3 Right = -Vector3.UnitX;
    public static readonly Vector3 Left = Vector3.UnitX;
    public static readonly Vector3 Forward = -Vector3.UnitY;
    public static readonly Vector3 Back = Vector3.UnitY;
    public static readonly Vector3 Up = Vector3.UnitZ;
    public static readonly Vector3 Down = -Vector3.UnitZ;

    /// <summary>"out" is away from the body and "in" towards its middle, for the given side.</summary>
    private static Vector3 Word(string word, bool rightSide) => word switch
    {
        "right" => Right,
        "left" => Left,
        "forward" or "front" => Forward,
        "back" or "backward" => Back,
        "up" => Up,
        "down" => Down,
        "out" => rightSide ? Right : Left,
        "in" => rightSide ? Left : Right,
        _ => throw new ArgumentException($"Unknown direction \"{word}\". Use up, down, forward, back, left, right, in, out."),
    };

    /// <summary>A direction given as words ("forward up") or as [x, y, z] in world space.</summary>
    public static Vector3 Parse(JsonNode node, bool rightSide, string what)
    {
        var direction = Vector3.Zero;
        if (node is JsonArray array)
            direction = Vector(array, what);
        else if (node is JsonValue value && value.TryGetValue<string>(out var text))
            foreach (var word in text.ToLowerInvariant().Split([' ', ',', '+', '-'], StringSplitOptions.RemoveEmptyEntries))
                direction += Word(word, rightSide);
        else
            throw new ArgumentException($"\"{what}\" must be direction words or [x, y, z].");

        return direction.LengthSquared() > 1e-8f
            ? Vector3.Normalize(direction)
            : throw new ArgumentException($"\"{what}\" does not point anywhere (opposite words cancel out).");
    }

    public static Vector3 Vector(JsonArray array, string what) => array.Count == 3
        ? new Vector3(Number(array[0], what), Number(array[1], what), Number(array[2], what))
        : throw new ArgumentException($"\"{what}\" must have three numbers [x, y, z].");

    public static float Number(JsonNode? node, string what)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<double>(out var d) && double.IsFinite(d)) return (float)d;
            if (value.TryGetValue<string>(out var s) && float.TryParse(s,
                    System.Globalization.CultureInfo.InvariantCulture, out var f) && float.IsFinite(f)) return f;
        }
        throw new ArgumentException($"\"{what}\" must be a number.");
    }

    /// <summary>The sum of the distances in {"right": 0.2, "up": 0.1, ...}, in meters.</summary>
    public static Vector3 Offset(JsonObject values, params string[] otherKeys)
    {
        var offset = Vector3.Zero;
        foreach (var (key, node) in values)
        {
            if (otherKeys.Contains(key)) continue;
            offset += Word(key.ToLowerInvariant(), rightSide: true) * Number(node, key);
        }
        return offset;
    }

    /// <summary>A unit vector as words, for results: (0, -0.9, 0.4) is "forward up".</summary>
    public static string Describe(Vector3 direction)
    {
        var parts = new (float Amount, string Name)[]
        {
            (Math.Abs(direction.X), direction.X > 0 ? "left" : "right"),
            (Math.Abs(direction.Y), direction.Y > 0 ? "back" : "forward"),
            (Math.Abs(direction.Z), direction.Z > 0 ? "up" : "down"),
        };
        return string.Join(' ', parts.OrderByDescending(p => p.Amount).Where(p => p.Amount > 0.38f).Select(p => p.Name));
    }
}
