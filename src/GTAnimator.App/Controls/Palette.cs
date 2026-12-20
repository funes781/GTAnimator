using Avalonia.Controls;
using Avalonia.Media;

namespace GTAnimator.App.Controls;

/// <summary>Brushes from the current light or dark theme, for controls that draw themselves.</summary>
internal static class Palette
{
    public static IBrush Brush(Control owner, string key) =>
        owner.TryFindResource(key, owner.ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Magenta;
}
