using System.Globalization;
using System.Text.Json;
using Avalonia;

namespace GTAnimator.App;

/// <summary>
/// Texts from locales/*.json. They go into the application resources, so XAML uses {DynamicResource key}
/// and a language change applies immediately. A new language = a new json file.
/// </summary>
public static class Loc
{
    private const string Fallback = "en";
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "locales");

    private static Dictionary<string, string> _texts = new();

    public static string Current { get; private set; } = Fallback;

    public static string T(string key) => _texts.GetValueOrDefault(key, key);

    public static IEnumerable<(string Code, string Name)> Available() =>
        Directory.EnumerateFiles(Folder, "*.json").Order()
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Select(code => (code, Read(code).GetValueOrDefault("language.name", code)));

    public static void LoadSaved() =>
        Load(Settings.Current.Language ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    public static void Load(string code)
    {
        if (!File.Exists(Path.Combine(Folder, code + ".json"))) code = Fallback;
        var texts = Read(Fallback);
        foreach (var (key, value) in Read(code)) texts[key] = value;
        _texts = texts;
        Current = code;
        foreach (var (key, value) in texts) Application.Current!.Resources[key] = value;
    }

    public static void Save()
    {
        Settings.Current.Language = Current;
        Settings.Current.Save();
    }

    private static Dictionary<string, string> Read(string code) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(Folder, code + ".json"))) ?? new();
}
