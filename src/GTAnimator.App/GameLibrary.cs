using GTAnimator.Formats;

namespace GTAnimator.App;

/// <summary>Index of GTA V files, read once per run (and again after the folder changes).</summary>
public static class GameLibrary
{
    private static Task<GameArchive>? _task;
    private static string? _folder;

    /// <summary>Reads the index in the background right after start, so the search opens instantly.</summary>
    public static void Preload()
    {
        // A possible error stays in the task; the user sees it only when searching.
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
