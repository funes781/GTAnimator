using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Styling;

namespace GTAnimator.App;

/// <summary>Makes the system caption buttons (and the frame) light or dark with the theme. Windows only.</summary>
internal static partial class DarkTitleBar
{
    private const int UseImmersiveDarkMode = 20;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, in int value, int size);

    /// <summary>Applies now and again whenever the theme changes.</summary>
    public static void Apply(Window window)
    {
        Update(window);
        window.ActualThemeVariantChanged += (_, _) => Update(window);
        window.Opened += (_, _) => Update(window);
    }

    private static void Update(Window window)
    {
        if (OperatingSystem.IsWindows() && window.TryGetPlatformHandle() is { } handle)
            _ = DwmSetWindowAttribute(handle.Handle, UseImmersiveDarkMode,
                window.ActualThemeVariant == ThemeVariant.Light ? 0 : 1, sizeof(int));
    }
}
