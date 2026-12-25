using System.Xml.Linq;
using GTAnimator.Core;
using GTAnimator.Formats.Gta;

namespace GTAnimator.Formats;

/// <summary>Builds a ped model from a skeleton and mesh files.</summary>
public static class PedSource
{
    // Components worn by default; masks, decals and vests are skipped.
    private static readonly string[] Parts = ["head", "hair", "uppr", "lowr", "feet", "hand", "jbib"];

    /// <summary>
    /// A model from the user's files (.ydd, .yft and their .xml). The skeleton comes from the .yft; without it,
    /// <paramref name="fallback"/> is called.
    /// </summary>
    public static PedModel FromFiles(IReadOnlyList<string> paths, Func<Skeleton> fallback)
    {
        static bool Is(string path, string extension) =>
            path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(extension + ".xml", StringComparison.OrdinalIgnoreCase);

        static bool IsXml(string path) => path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);

        var yft = paths.FirstOrDefault(p => Is(p, ".yft"));
        Skeleton skeleton;
        int[] map;
        if (yft is null)
        {
            skeleton = fallback();
            map = Enumerable.Range(0, skeleton.Bones.Count).ToArray();
        }
        else
            (skeleton, map) = IsXml(yft)
                ? YftSkeleton.ReadXml(XDocument.Load(yft).Root!)
                : YftSkeleton.Read(Resource.FromLooseFile(File.ReadAllBytes(yft)));

        var textures = TextureFiles.Beside(paths);
        var drawables = new List<DrawableData>();
        foreach (var path in paths)
        {
            if (path.EndsWith(".ytd", StringComparison.OrdinalIgnoreCase)) continue; // already among the textures
            if (!Is(path, ".ydd") && !Is(path, ".yft"))
                throw new InvalidDataException($"{Path.GetFileName(path)}: not a model file (.ydd / .yft).");
            if (IsXml(path))
                drawables.AddRange(Drawables.FromXml(XDocument.Load(path).Root!, map,
                    Path.GetDirectoryName(Path.GetFullPath(path))));
            else
            {
                var resource = Resource.FromLooseFile(File.ReadAllBytes(path));
                drawables.AddRange(Is(path, ".yft")
                    ? Drawables.Fragment(resource, map, textures)
                    : Drawables.Dictionary(resource, map, skeleton, textures)
                        .Select(d => Dress(d, textures)));
            }
        }

        var name = Path.GetFileName(yft ?? paths[0]).Split('.')[0];
        return Build(name, skeleton, drawables);
    }

    /// <summary>A component whose texture was not found by name gets the first one made for it, e.g. head_diff_000_a.</summary>
    internal static DrawableData Dress(DrawableData drawable, TextureFiles textures)
    {
        var parts = drawable.Name.Split('_');
        if (parts.Length < 2 || drawable.Meshes.All(m => m.Texture is not null)) return drawable;
        var fallback = textures.FirstNamed($"{parts[0]}_diff_{parts[1]}");
        return fallback is null
            ? drawable
            : drawable with { Meshes = drawable.Meshes.Select(m => m.Texture is null ? m with { Texture = fallback } : m).ToList() };
    }

    /// <summary>Takes the first variant of every body part.</summary>
    internal static PedModel Build(string name, Skeleton skeleton, List<DrawableData> drawables)
    {
        var chosen = drawables.Where(d => d.Meshes.Count > 0 && Parts.Contains(d.Name.Split('_')[0]))
            .GroupBy(d => d.Name.Split('_')[0])
            .Select(g => g.OrderBy(d => d.Name, StringComparer.Ordinal).First())
            .ToList();
        if (chosen.Count == 0) chosen = drawables; // unusual names: show everything

        var meshes = chosen.SelectMany(d => d.Meshes).ToList();
        if (meshes.Count == 0) throw new InvalidDataException($"{name}: no mesh found (.ydd is needed).");
        return new PedModel(name, skeleton, meshes);
    }
}
