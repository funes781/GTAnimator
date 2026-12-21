using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GTAnimator.Core;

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

        var ped = await LoadStartPedAsync(splash);
        await splash.Step(90, "splash.interface", pause: 50);
        var main = new MainWindow(ped);
        await splash.Step(100, "splash.ready", pause: 200);

        desktop.MainWindow = main;
        main.Show();
        splash.Close();
    }

    /// <summary>Reads the game index and the starting character while the splash screen is up.</summary>
    private static async Task<PedModel?> LoadStartPedAsync(SplashWindow splash)
    {
        if (!Core.Game.GtaV.IsInstalledIn(Settings.Current.GtaVPath)) return null;
        try
        {
            await splash.Step(50, "busy.game", pause: 50);
            var game = await GameLibrary.GtaV();
            await splash.Step(75, "busy.ped", pause: 50);
            return await Task.Run(() => MainWindow.LoadStartPed(game));
        }
        catch (Exception)
        {
            return null; // the main window tries again and shows what is wrong
        }
    }
}
