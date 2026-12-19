using System.Reflection;

namespace GTAnimator.App;

internal static class AppInfo
{
    /// <summary>"v0.0.1 · build 1a2b3c4": the version and the git commit this build came from.</summary>
    public static string VersionText { get; } = Describe();

    private static string Describe()
    {
        var full = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plus = full.IndexOf('+');
        if (plus < 0) return "v" + full;
        var build = full[(plus + 1)..];
        return $"v{full[..plus]} · build {build[..Math.Min(7, build.Length)]}";
    }
}
