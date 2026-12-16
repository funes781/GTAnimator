using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GTAnimator.Core;

namespace GTAnimator.App;

/// <summary>Wybór folderów gier: przy pierwszym uruchomieniu i z menu Edycja.</summary>
public partial class SetupWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new();
    private readonly bool _firstRun;

    public SetupWindow() : this(firstRun: true) { }

    public SetupWindow(bool firstRun)
    {
        _firstRun = firstRun;
        InitializeComponent();
        DarkTitleBar.Apply(this);

        GtaPath.Text = Settings.Current.GtaVPath ?? Game.GtaV.Detect();
        RdrPath.Text = Settings.Current.Rdr2Path ?? Game.Rdr2.Detect();
        Cancel.Content = Loc.T(firstRun ? "setup.exit" : "setup.cancel");
        Confirm.Content = Loc.T(firstRun ? "setup.continue" : "setup.save");

        GtaPath.TextChanged += (_, _) => Validate();
        RdrPath.TextChanged += (_, _) => Validate();
        GtaBrowse.Click += async (_, _) => await Browse(GtaPath, Game.GtaV);
        RdrBrowse.Click += async (_, _) => await Browse(RdrPath, Game.Rdr2);
        Cancel.Click += (_, _) => Close();
        Confirm.Click += (_, _) => Accept();
        Closed += (_, _) => _result.TrySetResult(false);
        Validate();
    }

    /// <summary>True po zatwierdzeniu, false po zamknięciu okna. Przy pierwszym uruchomieniu okno zamyka wywołujący.</summary>
    public Task<bool> Result => _result.Task;

    private async Task Browse(TextBox target, Game game)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = game.Name });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path) target.Text = path;
    }

    private void Validate()
    {
        var gta = Check(GtaPath, GtaStatus, Game.GtaV);
        var rdr = Check(RdrPath, RdrStatus, Game.Rdr2);
        // Przynajmniej jedna gra i żadnej wpisanej błędnej ścieżki.
        Confirm.IsEnabled = gta != false && rdr != false && (gta == true || rdr == true);
    }

    /// <summary>Null dla pustego pola, inaczej czy folder zawiera grę.</summary>
    private static bool? Check(TextBox box, TextBlock status, Game game)
    {
        if (string.IsNullOrWhiteSpace(box.Text))
        {
            status.Text = "";
            return null;
        }
        var found = game.IsInstalledIn(box.Text.Trim());
        status.Text = found ? Loc.T("setup.found") : string.Format(Loc.T("setup.missing"), game.Executables[0]);
        status.Foreground = new SolidColorBrush(Color.Parse(found ? "#7FB069" : "#E0707A"));
        return found;
    }

    private void Accept()
    {
        Settings.Current.GtaVPath = Clean(GtaPath.Text);
        Settings.Current.Rdr2Path = Clean(RdrPath.Text);
        Settings.Current.Save();
        _result.TrySetResult(true);
        if (!_firstRun) Close();
    }

    private static string? Clean(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.Trim();
}
