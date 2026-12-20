using Avalonia;
using Avalonia.Styling;

namespace GTAnimator.App;

/// <summary>Light, dark or follow the system. Saved in the settings as "light", "dark" or "system".</summary>
internal static class AppTheme
{
    public static string Current => Settings.Current.Theme is "light" or "dark" ? Settings.Current.Theme : "system";

    public static void Apply() => Apply(Current);

    public static void Apply(string mode)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = mode switch
            {
                "light" => ThemeVariant.Light,
                "dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
    }

    public static void Set(string mode)
    {
        Settings.Current.Theme = mode;
        Settings.Current.Save();
        Apply(mode);
    }
}
