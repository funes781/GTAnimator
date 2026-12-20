using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace GTAnimator.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>Brings the open window forward when the user starts the program a second time.</summary>
    public static void BringToFront()
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }) return;
        if (window.WindowState == Avalonia.Controls.WindowState.Minimized) window.WindowState = Avalonia.Controls.WindowState.Normal;
        window.Show();
        window.Activate();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Opened += OnSplashOpened;

            async void OnSplashOpened(object? sender, EventArgs e)
            {
                splash.Opened -= OnSplashOpened; // Show() after picking the games must not start the loading again
                await StartAsync(desktop, splash);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash)
    {
        // There is little to load so far, so the pauses keep the splash screen visible long enough to be seen.
        // New steps (e.g. indexing game files) go here.
        Settings.Load();
        AppTheme.Apply();
        Loc.LoadSaved();
        await splash.Step(35, "splash.settings");

        if (!Settings.Current.HasValidPaths())
        {
            var setup = new SetupWindow(firstRun: true);
            desktop.MainWindow = setup;
            setup.Show();
            splash.Hide();
            if (!await setup.Result)
            {
                desktop.Shutdown();
                return;
            }
            desktop.MainWindow = splash;
            splash.Show();
            setup.Close();
        }

        var main = new MainWindow();
        await splash.Step(80, "splash.interface");
        await splash.Step(100, "splash.ready");

        desktop.MainWindow = main;
        main.Show();
        splash.Close();
    }
}
