using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GTAnimator.Core;

/// <summary>A supported game: how to recognise its folder and where it usually is.</summary>
public sealed record Game(string Name, string FolderName, string RegistryName, string[] Executables)
{
    public static readonly Game GtaV = new("Grand Theft Auto V", "Grand Theft Auto V",
        "Grand Theft Auto V", ["GTA5.exe", "GTA5_Enhanced.exe"]);

    public static readonly Game Rdr2 = new("Red Dead Redemption 2", "Red Dead Redemption 2",
        "Red Dead Redemption 2", ["RDR2.exe"]);

    public bool IsInstalledIn(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && Executables.Any(exe => File.Exists(Path.Combine(folder, exe)));

    /// <summary>Looks for the game in the Rockstar registry keys and Steam libraries. Null when not found.</summary>
    public string? Detect() => Candidates().FirstOrDefault(IsInstalledIn);

    private IEnumerable<string> Candidates()
    {
        if (!OperatingSystem.IsWindows()) yield break;

        if (Registry.LocalMachine.OpenSubKey($@"SOFTWARE\WOW6432Node\Rockstar Games\{RegistryName}")
                ?.GetValue("InstallFolder") is string rockstar)
            yield return rockstar;

        if (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") is not string steam)
            yield break;

        var libraries = new List<string> { Path.GetFullPath(steam) };
        var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(list))
            libraries.AddRange(Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));

        foreach (var library in libraries)
            yield return Path.Combine(library, "steamapps", "common", FolderName);
    }
}
