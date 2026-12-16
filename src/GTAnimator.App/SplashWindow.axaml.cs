using Avalonia.Controls;

namespace GTAnimator.App;

public partial class SplashWindow : Window
{
    public SplashWindow() => InitializeComponent();

    public async Task Step(double progress, string textKey)
    {
        Status.Text = Loc.T(textKey);
        Progress.Value = progress;
        await Task.Delay(500);
    }
}
