using System.Xml.Linq;
using GTAnimator.Core;
using GTAnimator.Formats.Gta;

namespace GTAnimator.Formats;

/// <summary>Builds a prop from a drawable (.ydr or .ydr.xml).</summary>
public static class PropSource
{
    public static PropModel FromFile(string path)
    {
        var file = Path.GetFileName(path);
        var name = file.Split('.')[0];
        if (file.EndsWith(".ydr.xml", StringComparison.OrdinalIgnoreCase))
            return Build(name, Drawables.FromXml(XDocument.Load(path).Root!, [],
                Path.GetDirectoryName(Path.GetFullPath(path)))) with { Source = Path.GetFullPath(path) };
        if (file.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase))
            return FromResource(name, Resource.FromLooseFile(File.ReadAllBytes(path)), TextureFiles.Beside([path]))
                with { Source = Path.GetFullPath(path) };
        throw new InvalidDataException($"{file}: not a prop file (.ydr / .ydr.xml).");
    }

    // A prop is drawn as one rigid object, so no bone numbers are translated.
    internal static PropModel FromResource(string name, Resource resource, TextureFiles textures) =>
        Build(name, [Drawables.Single(resource, textures)]);

    private static PropModel Build(string name, List<DrawableData> drawables)
    {
        var meshes = drawables.SelectMany(d => d.Meshes).ToList();
        if (meshes.Count == 0) throw new InvalidDataException($"{name}: no mesh found.");
        return new PropModel(name, meshes);
    }
}
