using GTAnimator.Core;

namespace GTAnimator.Formats.Gta;

/// <summary>Texture dictionaries to look in, opened only as far as needed to find the asked names.</summary>
internal sealed class TextureFiles(IEnumerable<(string Name, Func<Resource> Open)> files)
{
    private readonly List<(string Name, Func<Resource> Open)> _files = files.ToList();
    private readonly Dictionary<int, (Resource Resource, Dictionary<string, int> Entries)?> _open = [];
    private readonly Dictionary<string, Texture?> _found = new(StringComparer.OrdinalIgnoreCase);

    public static TextureFiles None => new([]);

    /// <summary>The .ytd files lying loose in the folders of the given files.</summary>
    public static TextureFiles Beside(IEnumerable<string> paths) => new(paths
        .SelectMany(p => Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(p))!, "*.ytd"))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(p => (Path.GetFileNameWithoutExtension(p), (Func<Resource>)(() => Resource.FromLooseFile(File.ReadAllBytes(p))))));

    public Texture? Find(string name)
    {
        if (_found.TryGetValue(name, out var known)) return known;
        Texture? result = null;
        // A dictionary named like the texture is the likeliest to hold it.
        foreach (var i in Enumerable.Range(0, _files.Count)
                     .OrderByDescending(i => _files[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            if (Open(i) is { } file && file.Entries.TryGetValue(name, out var at))
            {
                result = Read(file.Resource, at);
                break;
            }
        return _found[name] = result;
    }

    /// <summary>The first texture of the first dictionary whose name starts like this; for ped components.</summary>
    public Texture? FirstNamed(string prefix)
    {
        var match = Enumerable.Range(0, _files.Count)
            .Where(i => _files[i].Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => _files[i].Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(-1);
        return match >= 0 && Open(match) is { } file && file.Entries.Count > 0
            ? Read(file.Resource, file.Entries.Values.First())
            : null;
    }

    private (Resource Resource, Dictionary<string, int> Entries)? Open(int index)
    {
        if (_open.TryGetValue(index, out var file)) return file;
        try
        {
            var resource = _files[index].Open();
            file = (resource, Entries(resource, 0));
        }
        catch (Exception e) when (IsDamaged(e))
        {
            file = null; // a model without one texture is still worth showing
        }
        return _open[index] = file;
    }

    /// <summary>The textures of a dictionary at <paramref name="at"/> (0 in a .ytd): name → where it is described.</summary>
    public static Dictionary<string, int> Entries(Resource r, int at)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var list = r.Pointer(at + 0x30);
        for (int i = 0, count = r.U16(at + 0x38); i < count; i++)
        {
            var texture = r.Pointer(list + i * 8);
            if (texture != 0) result[r.String(r.Pointer(texture + 0x28))] = texture;
        }
        return result;
    }

    public static Texture? Read(Resource r, int at)
    {
        try
        {
            return TextureDecoder.Decode(r.Data, r.Pointer(at + 0x70), r.U16(at + 0x50), r.U16(at + 0x52),
                r.U32(at + 0x58), r.U8(at + 0x5D));
        }
        catch (Exception e) when (IsDamaged(e))
        {
            return null;
        }
    }

    public static bool IsDamaged(Exception e) =>
        e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException
            or UnauthorizedAccessException;
}
