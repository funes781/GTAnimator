using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace GTAnimator.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Opened += OnSplashOpened;

            async void OnSplashOpened(object? sender, EventArgs e)
            {
                splash.Opened -= OnSplashOpened; // ponowne Show() po wyborze gier nie może startować od nowa
                await StartAsync(desktop, splash);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash)
    {
        // Ładowania jest na razie mało, więc pauzy trzymają ekran startowy na tyle długo, żeby dało się go zobaczyć.
        // Nowe kroki (np. indeks plików gry) dokłada się tutaj.
        Settings.Load();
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
