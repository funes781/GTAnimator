using Avalonia.Controls;
using Avalonia.Input;

namespace GTAnimator.App;

/// <summary>The custom title bar and the theme menu.</summary>
public partial class MainWindow
{
    private void BuildThemeMenu()
    {
        var items = new Dictionary<string, MenuItem> { ["system"] = ThemeSystem, ["light"] = ThemeLight, ["dark"] = ThemeDark };
        foreach (var (mode, item) in items)
        {
            item.IsChecked = mode == AppTheme.Current;
            item.Click += (_, _) =>
            {
                AppTheme.Set(mode);
                foreach (var (other, menu) in items) menu.IsChecked = other == mode;
            };
        }
    }

    // The system caption is replaced by our own bar, so dragging and double click have to be done here.
    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            BeginMoveDrag(e);
    }
}
