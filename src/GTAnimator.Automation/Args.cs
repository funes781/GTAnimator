using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace GTAnimator.Automation;

/// <summary>Typed access to tool arguments with error messages an AI can act on.</summary>
public sealed class Args(JsonObject values)
{
    public bool Has(string name) => values[name] is not null;

    /// <summary>A nested value as it came.</summary>
    public JsonNode? Node(string name) => values[name];

    public string Str(string name) =>
        OptStr(name) ?? throw new ArgumentException($"Missing required argument \"{name}\".");

    public string? OptStr(string name)
    {
        if (values[name] is not { } node) return null;
        if (node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)) return text;
        if (node is JsonValue number && number.TryGetValue<double>(out var n)) return n.ToString(CultureInfo.InvariantCulture);
        throw new ArgumentException($"\"{name}\" must be a non-empty string.");
    }

    public double Num(string name) =>
        OptNum(name) ?? throw new ArgumentException($"Missing required argument \"{name}\".");

    public double? OptNum(string name)
    {
        if (values[name] is not { } node) return null;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<double>(out var d) && double.IsFinite(d)) return d;
            if (value.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) &&
                double.IsFinite(d)) return d;
        }
        throw new ArgumentException($"\"{name}\" must be a number.");
    }

    public int? OptInt(string name)
    {
        var number = OptNum(name);
        if (number is null) return null;
        if (number % 1 != 0 || Math.Abs(number.Value) > int.MaxValue)
            throw new ArgumentException($"\"{name}\" must be a whole number.");
        return (int)number.Value;
    }

    public bool Bool(string name, bool fallback)
    {
        if (values[name] is not { } node) return fallback;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<bool>(out var b)) return b;
            if (value.TryGetValue<string>(out var s) && bool.TryParse(s, out b)) return b;
        }
        throw new ArgumentException($"\"{name}\" must be true or false.");
    }

    public static JsonArray Vec(Vector3 v) => new(Round(v.X), Round(v.Y), Round(v.Z));

    public static double Round(float value) => Math.Round(value, 3);
}
