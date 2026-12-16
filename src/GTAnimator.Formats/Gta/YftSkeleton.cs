using System.Numerics;
using System.Xml.Linq;
using GTAnimator.Core;

namespace GTAnimator.Formats.Gta;

/// <summary>Szkielet z modelu (.yft albo .yft.xml). FileToBone tłumaczy numery kości z pliku na numery w szkielecie.</summary>
internal static class YftSkeleton
{
    public static (Skeleton Skeleton, int[] FileToBone) Read(Resource r)
    {
        var drawable = r.Pointer(0x30);
        var skeleton = drawable == 0 ? 0 : r.Pointer(drawable + 0x18);
        if (skeleton == 0) throw new InvalidDataException("The character model has no skeleton.");
        return Order(Bones(r, skeleton));
    }

    /// <summary>Kości w kolejności z pliku; Parent to też numer z pliku.</summary>
    public static Bone[] Bones(Resource r, int skeleton)
    {
        var bones = r.Pointer(skeleton + 0x20);
        var source = new Bone[r.U16(skeleton + 0x5E)];
        for (var i = 0; i < source.Length; i++)
        {
            var at = bones + i * 80;
            source[i] = new Bone(r.String(r.Pointer(at + 0x38)), r.U16(at + 0x44), (short)r.U16(at + 0x32),
                new Vector3(r.F32(at + 0x10), r.F32(at + 0x14), r.F32(at + 0x18)),
                new Quaternion(r.F32(at), r.F32(at + 4), r.F32(at + 8), r.F32(at + 12)));
        }
        return source;
    }

    public static (Skeleton Skeleton, int[] FileToBone) ReadXml(XElement root)
    {
        var bones = root.Descendants("Skeleton").FirstOrDefault()?.Element("Bones")?.Elements("Item").ToList()
                    ?? throw new InvalidDataException("This XML has no skeleton.");
        return Order(bones.Select(b =>
        {
            var t = b.Element("Translation")!;
            var q = b.Element("Rotation")!;
            return new Bone((string?)b.Element("Name") ?? "", (ushort)Xml.Value(b, "Tag"),
                (int)Xml.Value(b, "ParentIndex"),
                new Vector3(Xml.Attribute(t, "x"), Xml.Attribute(t, "y"), Xml.Attribute(t, "z")),
                new Quaternion(Xml.Attribute(q, "x"), Xml.Attribute(q, "y"), Xml.Attribute(q, "z"), Xml.Attribute(q, "w")));
        }).ToArray());
    }

    /// <summary>Rodzic musi trafić na listę przed dzieckiem, a w pliku bywa odwrotnie.</summary>
    private static (Skeleton, int[]) Order(Bone[] source)
    {
        var result = new List<Bone>(source.Length);
        var map = new int[source.Length];
        Array.Fill(map, -1);

        void Add(int i)
        {
            if (map[i] >= 0) return;
            var parent = source[i].Parent;
            if (parent >= 0) Add(parent);
            map[i] = result.Count;
            result.Add(source[i] with { Parent = parent >= 0 ? map[parent] : -1 });
        }

        for (var i = 0; i < source.Length; i++) Add(i);
        return (new Skeleton(result), map);
    }
}
