using System.Globalization;
using System.Xml.Linq;

namespace GTAnimator.Formats.Gta;

/// <summary>Small helpers for CodeWalker style XML.</summary>
internal static class Xml
{
    public static IEnumerable<XElement> Items(XElement parent, string name) =>
        parent.Element(name)?.Elements("Item") ?? [];

    public static float Attribute(XElement element, string name) =>
        float.Parse(element.Attribute(name)!.Value, CultureInfo.InvariantCulture);

    /// <summary>The number in a child's value attribute; 0 when there is no such child.</summary>
    public static float Value(XElement parent, string name) =>
        parent.Element(name) is { } element ? Attribute(element, "value") : 0;

    public static float[] Numbers(string? text) =>
        (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Select(t => float.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();

    public static float[] Numbers(XElement parent, string name) => Numbers((string?)parent.Element(name));
}
