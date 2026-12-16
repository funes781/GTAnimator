using GTAnimator.Formats;

namespace GTAnimator.App;

/// <summary>Spis plików GTA V, czytany raz na uruchomienie (i ponownie po zmianie folderu).</summary>
public static class GameLibrary
{
    private static Task<GameArchive>? _task;
    private static string? _folder;

    /// <summary>Czyta spis w tle zaraz po starcie, żeby wyszukiwarka otwierała się od razu.</summary>
    public static void Preload()
    {
        // Ewentualny błąd zostaje w zadaniu; użytkownik zobaczy go dopiero przy wyszukiwaniu.
        if (Core.Game.GtaV.IsInstalledIn(Settings.Current.GtaVPath)) _ = GtaV();
    }

    public static Task<GameArchive> GtaV()
    {
        var folder = Settings.Current.GtaVPath;
        if (!Core.Game.GtaV.IsInstalledIn(folder))
            throw new InvalidOperationException(Loc.T("error.noGta"));

        if (_task is null || _folder != folder || _task.IsFaulted)
        {
            _folder = folder;
            _task = Task.Run(() => GameArchive.Scan(folder!));
        }
        return _task;
    }
}
