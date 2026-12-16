using GTAnimator.Core;
using GTAnimator.Formats.Gta;

namespace GTAnimator.Formats;

/// <summary>Archiwa GTA V: spis słowników animacji i szkielet postaci.</summary>
public sealed class GameArchive
{
    private static readonly string[] PedModels = ["mp_m_freemode_01.yft", "player_zero.yft"];

    private readonly Dictionary<string, RpfResource> _animations;
    private readonly List<RpfResource> _pedModels;
    private readonly Dictionary<string, (RpfResource Skeleton, List<RpfResource> Meshes)> _peds;
    private Skeleton? _pedSkeleton;

    private GameArchive(string folder, Dictionary<string, RpfResource> animations, List<RpfResource> pedModels,
        Dictionary<string, (RpfResource Skeleton, List<RpfResource> Meshes)> peds)
    {
        _peds = peds;
        PedNames = peds.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
        Folder = folder;
        _animations = animations;
        _pedModels = pedModels;
        AnimationNames = animations.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string Folder { get; }

    /// <summary>Nazwy modeli postaci, które da się wczytać.</summary>
    public IReadOnlyList<string> PedNames { get; }

    /// <summary>Nazwy słowników animacji bez rozszerzenia .ycd.</summary>
    public IReadOnlyList<string> AnimationNames { get; }

    /// <summary>Czyta spis wszystkich .rpf. Trwa kilka–kilkanaście sekund; wołać poza wątkiem interfejsu.</summary>
    public static GameArchive Scan(string folder)
    {
        var exe = Path.Combine(folder, "GTA5.exe");
        if (!File.Exists(exe)) exe = Path.Combine(folder, "GTA5_Enhanced.exe");
        var keys = Keys.FromExecutable(exe);

        var animations = new Dictionary<string, RpfResource>(StringComparer.OrdinalIgnoreCase);
        var models = new List<RpfResource>();
        // Pliki z katalogów pedów: ścieżka -> zasób (późniejsze nadpisują wcześniejsze).
        var files = new Dictionary<string, RpfResource>(StringComparer.OrdinalIgnoreCase);
        // Archiwa z update\ nadpisują bazowe, więc idą na końcu. Folder mods\ pomijamy.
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

                    if (resource.Name.EndsWith(".ycd", StringComparison.OrdinalIgnoreCase))
                        animations[resource.Name[..^4]] = resource;
                    else if (PedModels.Contains(resource.Name, StringComparer.OrdinalIgnoreCase))
                        models.Add(resource);
                });
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OverflowException)
            {
                // Uszkodzone albo cudze archiwum nie może zablokować reszty.
            }
        }

        if (animations.Count == 0) throw new InvalidDataException($"No animation files found in {folder}.");
        return new GameArchive(folder, animations, models, FindPeds(files.Values));
    }

    /// <summary>Ped to .yft, obok którego leży .ydd o tej samej nazwie albo katalog z częściami.</summary>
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
        // Peds "streamowani" mają osobny plik na każdy wariant części; czytamy tylko pierwsze.
        var files = meshes.Count == 1 ? meshes : meshes
            .GroupBy(f => f.Name.Split('_')[0], StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).First());
        var drawables = new List<DrawableData>();
        foreach (var file in files)
        {
            var found = Drawables.Dictionary(file.Open(), map, skeleton);
            // W plikach pojedynczych części nazwa modelu bywa pusta, wtedy mówi ją nazwa pliku.
            drawables.AddRange(found.Select(d => d.Name.Length > 0 ? d : d with { Name = file.Name[..^4].ToLowerInvariant() }));
        }
        return PedSource.Build(name, skeleton, drawables);
    }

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
