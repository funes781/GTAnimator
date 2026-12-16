using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace GTAnimator.App;

/// <summary>Ciemny pasek tytułu w Windows 10/11; na innych systemach nic nie robi.</summary>
internal static partial class DarkTitleBar
{
    private const int UseImmersiveDarkMode = 20;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, in int value, int size);

    public static void Apply(Window window)
    {
        if (OperatingSystem.IsWindows() && window.TryGetPlatformHandle() is { } handle)
            _ = DwmSetWindowAttribute(handle.Handle, UseImmersiveDarkMode, 1, sizeof(int));
    }
}
