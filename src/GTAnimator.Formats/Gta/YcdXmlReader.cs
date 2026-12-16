using System.Globalization;
using System.Xml.Linq;

namespace GTAnimator.Formats.Gta;

/// <summary>Czytnik .ycd.xml (format eksportu CodeWalkera).</summary>
internal static class YcdXmlReader
{
    public static List<ClipData> Read(string path)
    {
        var root = XDocument.Load(path).Root;
        if (root?.Name.LocalName != "ClipDictionary")
            throw new InvalidDataException("This XML is not an animation dictionary (.ycd.xml).");

        var animations = Xml.Items(root, "Animations").ToDictionary(a => (string?)a.Element("Hash") ?? "", ReadAnimation);
        var clips = new List<ClipData>();
        foreach (var clip in Xml.Items(root, "Clips"))
        {
            var isList = (string?)clip.Element("Type")?.Attribute("value") == "AnimationList";
            var parts = new List<ClipPart>();
            foreach (var item in isList ? Xml.Items(clip, "Animations") : [clip])
                if (animations.TryGetValue((string?)item.Element("AnimationHash") ?? "", out var animation))
                    parts.Add(new ClipPart(animation, Xml.Value(item, "StartTime"), Xml.Value(item, "EndTime")));
            if (parts.Count > 0) clips.Add(new ClipData((string?)clip.Element("Name") ?? "", parts));
        }
        return clips;
    }

    private static AnimationData ReadAnimation(XElement a) => new()
    {
        Frames = (int)Xml.Value(a, "FrameCount"),
        FramesPerSequence = (int)Xml.Value(a, "SequenceFrameLimit"),
        Duration = Xml.Value(a, "Duration"),
        Tracks = Xml.Items(a, "BoneIds").Select(b => ((ushort)Xml.Value(b, "BoneId"), (byte)Xml.Value(b, "Track"))).ToArray(),
        Sequences = Xml.Items(a, "Sequences")
            .Select(s => Xml.Items(s, "SequenceData")
                .Select(track => Xml.Items(track, "Channels").Select(ReadChannel).ToArray())
                .ToArray())
            .ToArray(),
    };

    private static Channel ReadChannel(XElement c)
    {
        var type = (string?)c.Element("Type")?.Attribute("value");
        switch (type)
        {
            case "StaticQuaternion":
                var q = c.Element("Value")!;
                return Channel.Constant(Xml.Attribute(q, "x"), Xml.Attribute(q, "y"), Xml.Attribute(q, "z"), Xml.Attribute(q, "w"));
            case "StaticVector3":
                var v = c.Element("Value")!;
                return Channel.Constant(Xml.Attribute(v, "x"), Xml.Attribute(v, "y"), Xml.Attribute(v, "z"));
            case "StaticFloat":
                return Channel.Constant(Xml.Value(c, "Value"));
            case "RawFloat" or "QuantizeFloat" or "LinearFloat":
                return Channel.Track(Xml.Numbers(c, "Values"));
            case "IndirectQuantizeFloat":
                return Channel.Track(Xml.Numbers(c, "Values"), Xml.Numbers(c, "Frames").Select(n => (uint)n).ToArray());
            case "CachedQuaternion1" or "CachedQuaternion2":
                return new Channel([], (int)Xml.Value(c, "QuatIndex"));
            default:
                throw new InvalidDataException($"Unknown animation channel type: {type}.");
        }
    }
}
