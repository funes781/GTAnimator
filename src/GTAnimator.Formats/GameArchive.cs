using GTAnimator.Core;
using GTAnimator.Formats.Gta;

namespace GTAnimator.Formats;

/// <summary>GTA V archives: the animation dictionary index and the character skeleton.</summary>
public sealed class GameArchive
{
    private static readonly string[] PedModels = ["mp_m_freemode_01.yft", "player_zero.yft"];

    private readonly Dictionary<string, RpfResource> _animations;
    private readonly List<RpfResource> _pedModels;
    private readonly Dictionary<string, (RpfResource Skeleton, List<RpfResource> Meshes)> _peds;
    private readonly Dictionary<string, RpfResource> _props;
    private readonly ILookup<string, RpfResource> _textures; // texture dictionaries by the folder they lie in
    private Skeleton? _pedSkeleton;

    private GameArchive(string folder, Dictionary<string, RpfResource> animations, List<RpfResource> pedModels,
        Dictionary<string, (RpfResource Skeleton, List<RpfResource> Meshes)> peds, Dictionary<string, RpfResource> props,
        ILookup<string, RpfResource> textures)
    {
        _textures = textures;
        _peds = peds;
        _props = props;
        PropNames = props.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
        PedNames = peds.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
        Folder = folder;
        _animations = animations;
        _pedModels = pedModels;
        AnimationNames = animations.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string Folder { get; }

    /// <summary>Names of the character models that can be loaded.</summary>
    public IReadOnlyList<string> PedNames { get; }

    /// <summary>Names of the drawables (.ydr) that can be loaded as props.</summary>
    public IReadOnlyList<string> PropNames { get; }

    /// <summary>Animation dictionary names without the .ycd extension.</summary>
    public IReadOnlyList<string> AnimationNames { get; }

    /// <summary>Reads the index of every .rpf. Takes a few to a dozen seconds; call off the UI thread.</summary>
    public static GameArchive Scan(string folder)
    {
        var exe = Path.Combine(folder, "GTA5.exe");
        if (!File.Exists(exe)) exe = Path.Combine(folder, "GTA5_Enhanced.exe");
        var keys = Keys.FromExecutable(exe);

        var animations = new Dictionary<string, RpfResource>(StringComparer.OrdinalIgnoreCase);
        var models = new List<RpfResource>();
        var props = new Dictionary<string, RpfResource>(StringComparer.OrdinalIgnoreCase);
        // Files from ped directories: path -> resource (later ones override earlier ones).
        var files = new Dictionary<string, RpfResource>(StringComparer.OrdinalIgnoreCase);
        var textures = new Dictionary<string, RpfResource>(StringComparer.OrdinalIgnoreCase);
        // Archives in update\ override the base ones, so they come last. The mods\ folder is skipped.
        var archives = Directory.EnumerateFiles(folder, "*.rpf", SearchOption.AllDirectories)
            .Select(path => (path, relative: Path.GetRelativePath(folder, path)))
            .Where(a => !a.relative.StartsWith("mods", StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.relative.StartsWith("update", StringComparison.OrdinalIgnoreCase))
            .ThenBy(a => a.relative, StringComparer.OrdinalIgnoreCase);

        foreach (var (path, _) in archives)
        {
            try
            {
                Rpf.Scan(path, keys, resource =>
                {
                    if (resource.Folder.Contains("ped", StringComparison.OrdinalIgnoreCase) &&
                        (resource.Name.EndsWith(".yft", StringComparison.OrdinalIgnoreCase) ||
                         resource.Name.EndsWith(".ydd", StringComparison.OrdinalIgnoreCase)))
                        files[resource.Folder + "/" + resource.Name] = resource;

                    if (resource.Name.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase))
                        props[resource.Name[..^4]] = resource;

                    if (resource.Name.EndsWith(".ytd", StringComparison.OrdinalIgnoreCase))
                        textures[resource.Folder + "/" + resource.Name] = resource;

                    if (resource.Name.EndsWith(".ycd", StringComparison.OrdinalIgnoreCase))
                        animations[resource.Name[..^4]] = resource;
                    else if (PedModels.Contains(resource.Name, StringComparer.OrdinalIgnoreCase))
                        models.Add(resource);
                });
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OverflowException)
            {
                // A damaged or foreign archive must not block the rest.
            }
        }

        if (animations.Count == 0) throw new InvalidDataException($"No animation files found in {folder}.");
        return new GameArchive(folder, animations, models, FindPeds(files.Values), props,
            textures.Values.ToLookup(f => f.Folder, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>A ped is a .yft next to a .ydd of the same name or a directory of components.</summary>
    private static Dictionary<string, (RpfResource, List<RpfResource>)> FindPeds(IEnumerable<RpfResource> files)
    {
        var all = files.ToList();
        var folders = all.Where(f => f.Name.EndsWith(".ydd", StringComparison.OrdinalIgnoreCase))
            .ToLookup(f => f.Folder, StringComparer.OrdinalIgnoreCase);

        var peds = new Dictionary<string, (RpfResource, List<RpfResource>)>(StringComparer.OrdinalIgnoreCase);
        foreach (var yft in all.Where(f => f.Name.EndsWith(".yft", StringComparison.OrdinalIgnoreCase)))
        {
            var name = yft.Name[..^4];
            var meshes = folders[yft.Folder]
                .Where(f => f.Name.Equals(name + ".ydd", StringComparison.OrdinalIgnoreCase))
                .Concat(folders[yft.Folder + "/" + name]).Concat(folders[yft.Folder + "/" + name + ".rpf"])
                .ToList();
            if (meshes.Count > 0) peds[name] = (yft, meshes);
        }
        return peds;
    }

    public PedModel LoadPed(string name)
    {
        var (yft, meshes) = _peds[name];
        var (skeleton, map) = YftSkeleton.Read(yft.Open());
        // "Streamed" peds have a separate file for every component variant; only the first ones are read.
        var files = meshes.Count == 1 ? meshes : meshes
            .GroupBy(f => f.Name.Split('_')[0], StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).First());
        // A ped's textures lie in <name>.ytd beside the skeleton, or one per file in its folder of components.
        var textures = Files(_textures[yft.Folder].Where(f => f.Name.Equals(name + ".ytd", StringComparison.OrdinalIgnoreCase))
            .Concat(_textures[yft.Folder + "/" + name]).Concat(_textures[yft.Folder + "/" + name + ".rpf"]));
        var drawables = new List<DrawableData>();
        foreach (var file in files)
        {
            var found = Drawables.Dictionary(file.Open(), map, skeleton, textures);
            // In single component files the model name is sometimes empty; the file name gives it then.
            drawables.AddRange(found.Select(d => d.Name.Length > 0 ? d : d with { Name = file.Name[..^4].ToLowerInvariant() })
                .Select(d => PedSource.Dress(d, textures)));
        }
        return PedSource.Build(name, skeleton, drawables);
    }

    public PropModel LoadProp(string name)
    {
        var drawable = _props[name];
        // Textures a prop does not carry itself are in a dictionary of its archive, often one named like it.
        var textures = Files(_textures[drawable.Folder].OrderByDescending(f =>
            f.Name.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase) ||
            f.Name.StartsWith(name + "+", StringComparison.OrdinalIgnoreCase)));
        return PropSource.FromResource(name, drawable.Open(), textures);
    }

    private static TextureFiles Files(IEnumerable<RpfResource> files) =>
        new(files.Select(f => (f.Name[..^4], (Func<Resource>)f.Open)));

    public AnimationFile OpenAnimation(string name) =>
        AnimationFile.FromResource(name + ".ycd", _animations[name].Open());

    public Skeleton PedSkeleton()
    {
        if (_pedSkeleton is not null) return _pedSkeleton;
        foreach (var model in PedModels)
        foreach (var resource in _pedModels.Where(m => m.Name.Equals(model, StringComparison.OrdinalIgnoreCase)))
            return _pedSkeleton = YftSkeleton.Read(resource.Open()).Skeleton;
        throw new InvalidDataException("Character model not found in the game files.");
    }
}
