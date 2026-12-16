using System.Text.Json;
using GTAnimator.Core;

namespace GTAnimator.App;

/// <summary>Ustawienia użytkownika w %APPDATA%\GTAnimator\settings.json.</summary>
public sealed class Settings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GTAnimator", "settings.json");

    public static Settings Current { get; private set; } = new();

    public string? Language { get; set; }
    public string? GtaVPath { get; set; }
    public string? Rdr2Path { get; set; }

    /// <summary>Czy jest choć jedna ścieżka i każda zapisana wskazuje na zainstalowaną grę.</summary>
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
            // Uszkodzony plik traktujemy jak pierwsze uruchomienie.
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
            // Brak zapisu nie może wywracać programu; ustawienia obowiązują do zamknięcia.
        }
    }
}
