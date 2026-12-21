using Avalonia.Controls;
using Avalonia.Input;

namespace GTAnimator.App;

/// <summary>The custom title bar.</summary>
public partial class MainWindow
{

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
