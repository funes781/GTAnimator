using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace GTAnimator.App;

/// <summary>Edit → Settings: interface, language, game folders and keyboard shortcuts. Every change applies at once.</summary>
public partial class SettingsWindow : Window
{
    private string? _capturing; // the action waiting for a new key

    public SettingsWindow()
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);

        ChangePaths.Click += async (_, _) =>
        {
            await new SetupWindow(firstRun: false).ShowDialog(this);
            GameLibrary.Preload();
            ShowPaths();
        };
        Textures.IsChecked = Settings.Current.ShowTextures;
        Textures.IsCheckedChanged += (_, _) => Settings.Current.SetShowTextures(Textures.IsChecked == true);
        ResetKeys.Click += (_, _) =>
        {
            KeyMap.Reset();
            _capturing = null;
            BuildKeys();
        };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);

        BuildThemes();
        BuildLanguages();
        BuildKeys();
        ShowPaths();
    }

    private void BuildThemes()
    {
        Themes.Children.Clear();
        foreach (var mode in new[] { "system", "light", "dark" })
        {
            var item = new RadioButton { Content = Loc.T("theme." + mode), GroupName = "theme", IsChecked = mode == AppTheme.Current };
            item.Click += (_, _) => AppTheme.Set(mode);
            Themes.Children.Add(item);
        }
    }

    private void BuildLanguages()
    {
        foreach (var (code, name) in Loc.Available())
        {
            var item = new RadioButton { Content = name, GroupName = "language", IsChecked = code == Loc.Current };
            item.Click += (_, _) =>
            {
                Loc.Load(code);
                Loc.Save();
                // Texts set from code do not follow the language by themselves.
                BuildThemes();
                BuildKeys();
                ShowPaths();
            };
            Languages.Children.Add(item);
        }
    }

    private void ShowPaths()
    {
        GtaPath.Text = string.IsNullOrWhiteSpace(Settings.Current.GtaVPath) ? Loc.T("settings.noPath") : Settings.Current.GtaVPath;
        RdrPath.Text = string.IsNullOrWhiteSpace(Settings.Current.Rdr2Path) ? Loc.T("settings.noPath") : Settings.Current.Rdr2Path;
    }

    private void BuildKeys()
    {
        Keys.Children.Clear();
        foreach (var (id, _) in KeyMap.Actions)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,140") };
            row.Children.Add(new TextBlock { Text = Loc.T("keys." + id), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            // Not focusable: a focused button would react to Space or Enter being assigned.
            var button = new Button
            {
                Content = _capturing == id ? Loc.T("settings.pressKey") : KeyMap.Get(id).ToString(),
                Focusable = false,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            };
            button.Click += (_, _) =>
            {
                _capturing = id;
                BuildKeys();
            };
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            Keys.Children.Add(row);
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_capturing is null)
        {
            if (e.Key != Key.Escape) return;
            Close();
        }
        else
        {
            // Modifiers alone are not a shortcut; Escape keeps the old key.
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
                or Key.LWin or Key.RWin) return;
            if (e.Key != Key.Escape) KeyMap.Set(_capturing, e.Key);
            _capturing = null;
            BuildKeys();
        }
        e.Handled = true;
    }
}
