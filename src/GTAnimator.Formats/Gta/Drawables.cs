using System.Numerics;
using System.Xml.Linq;
using GTAnimator.Core;

namespace GTAnimator.Formats.Gta;

/// <summary>A named model (e.g. "head_000_r") and its highest detail meshes.</summary>
internal sealed record DrawableData(string Name, List<Mesh> Meshes);

/// <summary>Reads meshes from .ydr / .ydd / .yft (binary and XML). Bone numbers are translated through fileToBone.</summary>
internal static class Drawables
{
    /// <summary>Model dictionary (.ydd).</summary>
    public static List<DrawableData> Dictionary(Resource r, int[] fileToBone, Skeleton? ped = null,
        TextureFiles? textures = null)
    {
        var list = r.Pointer(0x30);
        var result = new List<DrawableData>();
        for (int i = 0, count = r.U16(0x38); i < count; i++)
        {
            var at = r.Pointer(list + i * 8);
            if (at != 0) result.Add(Read(r, at, fileToBone, Tags(ped), textures));
        }
        return result;
    }

    /// <summary>A lone model (.ydr): the resource starts with it.</summary>
    public static DrawableData Single(Resource r, TextureFiles? textures = null) => Read(r, 0, [], null, textures);

    /// <summary>The model embedded in a .yft, if any.</summary>
    public static List<DrawableData> Fragment(Resource r, int[] fileToBone, TextureFiles? textures = null)
    {
        var at = r.Pointer(0x30);
        return at == 0 ? [] : [Read(r, at, fileToBone, null, textures)];
    }

    private static Dictionary<ushort, int>? Tags(Skeleton? ped) =>
        ped?.Bones.Select((bone, i) => (bone.Tag, i)).DistinctBy(x => x.Tag).ToDictionary(x => x.Tag, x => x.i);

    /// <summary>A bone the ped does not have is replaced by the nearest ancestor it has.</summary>
    private static int[] Match(Bone[] own, Dictionary<ushort, int> tags, int[] fallback)
    {
        var result = new int[own.Length];
        for (var i = 0; i < own.Length; i++)
        {
            var at = i;
            while (at >= 0 && !tags.ContainsKey(own[at].Tag)) at = own[at].Parent;
            result[i] = at >= 0 ? tags[own[at].Tag] : fallback.Length > 0 ? fallback[0] : -1;
        }
        return result;
    }

    private const uint DiffuseSampler = 0xF1FE2B71;

    /// <summary>What each shader of a model draws with: its color texture, taken from the model itself or the files.</summary>
    private static List<(Texture? Texture, bool CutOut)> Materials(Resource r, int group, TextureFiles? files)
    {
        var result = new List<(Texture?, bool)>();
        if (group == 0 || files is null) return result;
        try
        {
            var embedded = r.Pointer(group + 8);
            var own = embedded != 0 ? TextureFiles.Entries(r, embedded) : [];
            var shaders = r.Pointer(group + 0x10);
            for (int i = 0, count = r.U16(group + 0x18); i < count; i++)
            {
                var shader = r.Pointer(shaders + i * 8);
                var parameters = r.Pointer(shader);
                int total = r.U8(shader + 0x10), values = 0;
                // The names of the parameters follow them and their values (16 bytes per vector).
                for (var p = 0; p < total; p++) values += r.U8(parameters + p * 16) * 16;
                var names = parameters + total * 16 + values;

                string? diffuse = null;
                for (var p = 0; p < total; p++)
                {
                    // Type 0 is a texture; the others are numbers.
                    if (r.U8(parameters + p * 16) != 0 || r.U32(names + p * 4) != DiffuseSampler) continue;
                    var texture = r.Pointer(parameters + p * 16 + 8);
                    if (texture != 0) diffuse = r.String(r.Pointer(texture + 0x28));
                }

                var found = diffuse is null ? null
                    : own.TryGetValue(diffuse, out var at) ? TextureFiles.Read(r, at)
                    : files.Find(diffuse);
                // Render bucket 0 is solid; there the alpha channel of a texture means something else.
                result.Add((found, r.U8(shader + 0x11) != 0));
            }
        }
        catch (Exception e) when (TextureFiles.IsDamaged(e))
        {
            // Drawn grey rather than not at all.
        }
        return result;
    }

    private static DrawableData Read(Resource r, int at, int[] fileToBone, Dictionary<ushort, int>? tags,
        TextureFiles? textures)
    {
        var materials = Materials(r, r.Pointer(at + 0x10), textures);
        var meshes = new List<Mesh>();
        // Player character components have their own skeletons; bone numbers then refer to those.
        var own = r.Pointer(at + 0x18);
        if (own != 0 && tags is not null) fileToBone = Match(YftSkeleton.Bones(r, own), tags, fileToBone);
        var header = r.Pointer(at + 0x50);
        if (header != 0)
        {
            var models = r.Pointer(header);
            for (int m = 0, count = r.U16(header + 8); m < count; m++)
            {
                var model = r.Pointer(models + m * 8);
                var geometries = r.Pointer(model + 8);
                var mapping = r.Pointer(model + 0x20);
                for (int g = 0, total = r.U16(model + 0x10); g < total; g++)
                {
                    if (Geometry(r, r.Pointer(geometries + g * 8), fileToBone) is not { } mesh) continue;
                    var shader = mapping != 0 ? r.U16(mapping + g * 2) : 0;
                    meshes.Add(shader < materials.Count
                        ? mesh with { Texture = materials[shader].Texture, CutOut = materials[shader].CutOut }
                        : mesh);
                }
            }
        }
        return new DrawableData(Trim(r.String(r.Pointer(at + 0xA8))), meshes);
    }

    private static Mesh? Geometry(Resource r, int at, int[] fileToBone)
    {
        int vertices = r.Pointer(at + 0x18), indices = r.Pointer(at + 0x38);
        if (vertices == 0 || indices == 0) return null;

        int stride = r.U16(vertices + 8), count = (int)r.U32(vertices + 0x18);
        var data = r.Pointer(vertices + 0x10);
        var declaration = r.Pointer(vertices + 0x30);
        var flags = r.U32(declaration);
        var types = BitConverter.ToUInt64(r.Data, declaration + 8);

        int Type(int component) => (flags >> component & 1) == 0 ? 0 : (int)(types >> component * 4 & 0xF);
        int Offset(int component)
        {
            var offset = 0;
            for (var i = 0; i < component; i++)
                offset += Type(i) switch { 1 or 2 or 8 or 9 or 10 => 4, 3 or 5 => 8, 6 => 12, 7 => 16, _ => 0 };
            return offset;
        }

        // Components: 0 position, 1 weights, 2 bone numbers, 3 normal, 6 first texture coordinates.
        if (Type(0) != 6) return null;
        int weights = Type(1) == 0 ? -1 : Offset(1), bones = Type(2) == 0 ? -1 : Offset(2), normalType = Type(3);
        var normalAt = Offset(3);
        int uvType = Type(6), uvAt = Offset(6);

        var palette = r.Pointer(at + 0x68);
        int paletteCount = r.U16(at + 0x72);

        var builder = new MeshBuilder(count, fileToBone);
        if (uvType is 1 or 5) builder.UVs = new Vector2[count];
        for (var v = 0; v < count; v++)
        {
            var p = data + v * stride;
            if (builder.UVs is { } uvs)
                uvs[v] = uvType == 5
                    ? new Vector2(r.F32(p + uvAt), r.F32(p + uvAt + 4))
                    : new Vector2((float)BitConverter.ToHalf(r.Data, p + uvAt), (float)BitConverter.ToHalf(r.Data, p + uvAt + 2));
            builder.Positions[v] = new Vector3(r.F32(p), r.F32(p + 4), r.F32(p + 8));
            var n = p + normalAt;
            builder.Normals[v] = normalType switch
            {
                6 => new Vector3(r.F32(n), r.F32(n + 4), r.F32(n + 8)),
                3 => new Vector3((float)BitConverter.ToHalf(r.Data, n), (float)BitConverter.ToHalf(r.Data, n + 2),
                    (float)BitConverter.ToHalf(r.Data, n + 4)),
                10 => new Vector3((sbyte)r.U8(n), (sbyte)r.U8(n + 1), (sbyte)r.U8(n + 2)) / 127,
                _ => Vector3.Zero,
            };
            if (weights < 0 || bones < 0) continue;
            for (var i = 0; i < 4; i++)
            {
                int index = r.U8(p + bones + i);
                if (index < paletteCount) index = r.U16(palette + index * 2);
                builder.Bind(v, i, index, r.U8(p + weights + i) / 255f);
            }
        }

        var triangles = new ushort[r.U32(indices + 8)];
        var first = r.Pointer(indices + 0x10);
        for (var i = 0; i < triangles.Length; i++) triangles[i] = r.U16(first + i * 2);
        return builder.Build(triangles);
    }

    /// <summary>.ydd.xml (many models) or .yft.xml (one).</summary>
    /// <param name="folder">Where the model lies; its textures are .dds files there or in a folder named after it.</param>
    public static List<DrawableData> FromXml(XElement root, int[] fileToBone, string? folder = null)
    {
        var drawables = root.Name.LocalName switch
        {
            "DrawableDictionary" => root.Elements("Item"),
            "Fragment" => root.Elements("Drawable"),
            "Drawable" => [root],
            _ => throw new InvalidDataException($"Unsupported model XML: {root.Name.LocalName}."),
        };

        var loaded = new Dictionary<string, Texture?>(StringComparer.OrdinalIgnoreCase);
        return drawables.Select(d =>
        {
            var name = Trim((string?)d.Element("Name") ?? "");
            var shaders = d.Element("ShaderGroup") is { } group ? Xml.Items(group, "Shaders").ToList() : [];
            var materials = shaders.Select(s => (
                Texture: folder is null ? null : DdsTexture(folder, name, Diffuse(s), loaded),
                CutOut: s.Element("RenderBucket") is { } bucket && Xml.Attribute(bucket, "value") != 0)).ToList();

            var meshes = new List<Mesh>();
            foreach (var geometry in Xml.Items(d, "DrawableModelsHigh").SelectMany(model => Xml.Items(model, "Geometries")))
            {
                if (GeometryXml(geometry, fileToBone) is not { } mesh) continue;
                var shader = (int)Xml.Value(geometry, "ShaderIndex");
                meshes.Add(shader >= 0 && shader < materials.Count
                    ? mesh with { Texture = materials[shader].Texture, CutOut = materials[shader].CutOut }
                    : mesh);
            }
            return new DrawableData(name, meshes);
        }).ToList();
    }

    private static string? Diffuse(XElement shader) => Xml.Items(shader, "Parameters")
        .FirstOrDefault(p => "DiffuseSampler".Equals((string?)p.Attribute("name"), StringComparison.OrdinalIgnoreCase))
        ?.Element("Name")?.Value;

    private static Texture? DdsTexture(string folder, string model, string? name, Dictionary<string, Texture?> loaded)
    {
        // The name comes from the file being read: it must not lead out of the folder.
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name)) return null;
        if (loaded.TryGetValue(name, out var known)) return known;
        var path = new[] { Path.Combine(folder, Path.GetFileName(model), name + ".dds"), Path.Combine(folder, name + ".dds") }
            .FirstOrDefault(File.Exists);
        try
        {
            return loaded[name] = path is null ? null : TextureDecoder.Dds(File.ReadAllBytes(path));
        }
        catch (Exception e) when (TextureFiles.IsDamaged(e))
        {
            return loaded[name] = null;
        }
    }

    private static Mesh? GeometryXml(XElement geometry, int[] fileToBone)
    {
        var buffer = geometry.Element("VertexBuffer");
        var layout = buffer?.Element("Layout")?.Elements().Select(e => e.Name.LocalName).ToList();
        var text = (string?)(buffer?.Element("Data") ?? buffer?.Element("Data2"));
        var indices = (string?)geometry.Element("IndexBuffer")?.Element("Data");
        if (layout is null || text is null || indices is null || layout.FirstOrDefault() != "Position") return null;

        var palette = ((string?)geometry.Element("BoneIDs") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse).ToArray();

        // Data follows the Layout order; only the first four kinds of components are needed.
        int weights = -1, bones = -1, normal = -1, uv = -1, column = 0;
        foreach (var component in layout)
        {
            if (component == "BlendWeights") weights = column;
            if (component == "BlendIndices") bones = column;
            if (component == "Normal") normal = column;
            if (component == "TexCoord0") uv = column;
            var width = component switch
            {
                "Position" or "Normal" => 3, "BlendWeights" or "BlendIndices" or "Colour0" or "Colour1" => 4, _ => 0,
            };
            if (width == 0) break; // the first texture coordinates are the last thing needed
            column += width;
        }

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var builder = new MeshBuilder(lines.Length, fileToBone);
        if (uv >= 0) builder.UVs = new Vector2[lines.Length];
        for (var v = 0; v < lines.Length; v++)
        {
            var n = Xml.Numbers(lines[v]);
            if (builder.UVs is { } uvs && uv + 1 < n.Length) uvs[v] = new Vector2(n[uv], n[uv + 1]);
            builder.Positions[v] = new Vector3(n[0], n[1], n[2]);
            if (normal >= 0) builder.Normals[v] = new Vector3(n[normal], n[normal + 1], n[normal + 2]);
            if (weights < 0 || bones < 0) continue;
            for (var i = 0; i < 4; i++)
            {
                var index = (int)n[bones + i];
                if (index < palette.Length) index = palette[index];
                builder.Bind(v, i, index, n[weights + i] / 255f);
            }
        }
        return builder.Build(Xml.Numbers(indices).Select(i => (ushort)i).ToArray());
    }

    /// <summary>"head_000_r.#dr" -> "head_000_r".</summary>
    private static string Trim(string name)
    {
        var dot = name.IndexOf('.');
        return (dot < 0 ? name : name[..dot]).ToLowerInvariant();
    }

    private sealed class MeshBuilder(int count, int[] fileToBone)
    {
        public Vector3[] Positions { get; } = new Vector3[count];
        public Vector3[] Normals { get; } = new Vector3[count];
        private readonly int[] _bones = new int[count * 4];
        private readonly float[] _weights = new float[count * 4];
        public Vector2[]? UVs { get; set; }

        public void Bind(int vertex, int slot, int fileBone, float weight)
        {
            if (fileBone < 0 || fileBone >= fileToBone.Length) return;
            _bones[vertex * 4 + slot] = fileToBone[fileBone];
            _weights[vertex * 4 + slot] = weight;
        }

        public Mesh? Build(ushort[] triangles) =>
            count == 0 || triangles.Any(i => i >= count) ? null
                : new Mesh(Positions, Normals, _bones, _weights, triangles) { UVs = UVs };
    }
}
