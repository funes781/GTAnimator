using System.Reflection;

namespace GTAnimator.App;

internal static class AppInfo
{
    /// <summary>"GTAnimator (0.0.4)": the window title, version without the git suffix.</summary>
    public static string Title { get; } = $"GTAnimator ({Version()})";

    private static string Version()
    {
        var full = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plus = full.IndexOf('+');
        return plus < 0 ? full : full[..plus];
    }
}
