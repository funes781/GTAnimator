using System.Text.Json;
using GTAnimator.Core;

namespace GTAnimator.App;

/// <summary>User settings in %APPDATA%\GTAnimator\settings.json.</summary>
public sealed class Settings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GTAnimator", "settings.json");

    public static Settings Current { get; private set; } = new();

    public string? Language { get; set; }
    public string? Theme { get; set; }
    public string? GtaVPath { get; set; }
    public string? Rdr2Path { get; set; }
    /// <summary>Whether the view draws models with their textures.</summary>
    public bool ShowTextures { get; set; } = true;
    /// <summary>Changed shortcuts: action id to key name.</summary>
    public Dictionary<string, string>? Keys { get; set; }

    /// <summary>Raised when something the view draws with changes.</summary>
    public static event Action? ViewChanged;

    public void SetShowTextures(bool show)
    {
        ShowTextures = show;
        Save();
        ViewChanged?.Invoke();
    }

    /// <summary>Whether there is at least one path and every saved one points to an installed game.</summary>
    public bool HasValidPaths()
    {
        (Game Game, string? Path)[] saved = [(Game.GtaV, GtaVPath), (Game.Rdr2, Rdr2Path)];
        var set = saved.Where(s => !string.IsNullOrWhiteSpace(s.Path)).ToList();
        return set.Count > 0 && set.All(s => s.Game.IsInstalledIn(s.Path));
    }

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged file is treated like a first run.
            Current = new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A failed save must not crash the program; the settings last until it is closed.
        }
    }
}
