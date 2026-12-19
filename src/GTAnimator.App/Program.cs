using Avalonia;
using Avalonia.Threading;

namespace GTAnimator.App;

internal static class Program
{
    private const string MutexName = @"Local\GTAnimator.SingleInstance";
    private const string ActivateName = @"Local\GTAnimator.Activate";

    [STAThread]
    public static void Main(string[] args)
    {
        // Named wait handles only exist on Windows; other systems get their own guard with the Linux/macOS work.
        if (!OperatingSystem.IsWindows())
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return;
        }

        // Only one copy at a time: two would fight over the settings file and the control port.
        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            WakeRunningCopy();
            return;
        }

        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateName);
        new Thread(() =>
        {
            while (wake.WaitOne()) Dispatcher.UIThread.Post(App.BringToFront);
        }) { IsBackground = true, Name = "single-instance" }.Start();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Asks the copy that is already running to come to the front.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WakeRunningCopy()
    {
        try
        {
            using var activate = EventWaitHandle.OpenExisting(ActivateName);
            activate.Set();
        }
        catch (Exception e) when (e is WaitHandleCannotBeOpenedException or UnauthorizedAccessException)
        {
            // The other copy is still starting up; there is no window to bring forward yet.
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
