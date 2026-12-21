using Avalonia.Controls;

namespace GTAnimator.App;

public partial class SplashWindow : Window
{
    public SplashWindow() => InitializeComponent();

    /// <summary>Shows the next stage. The pause keeps a stage with no real work readable.</summary>
    public async Task Step(double progress, string textKey, int pause = 500)
    {
        Status.Text = Loc.T(textKey);
        Progress.Value = progress;
        await Task.Delay(pause);
    }
}
