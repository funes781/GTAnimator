using Avalonia.Controls;
using Avalonia.Input;

namespace GTAnimator.App;

/// <summary>Wyszukiwarka nazw (animacji albo pedów). Zwraca wybraną nazwę albo null.</summary>
public partial class SearchWindow : Window
{
    private const int Limit = 500;
    private readonly IReadOnlyList<string> _names = [];

    public SearchWindow() => InitializeComponent();

    public SearchWindow(IReadOnlyList<string> names, string titleKey = "search.title", string hintKey = "search.hint") : this()
    {
        _names = names;
        Title = Loc.T(titleKey);
        DarkTitleBar.Apply(this);
        Query.PlaceholderText = Loc.T(hintKey);

        Query.TextChanged += (_, _) => Filter();
        OpenButton.Click += (_, _) => Accept();
        Results.DoubleTapped += (_, _) => Accept();
        Results.SelectionChanged += (_, _) => OpenButton.IsEnabled = Results.SelectedItem is not null;
        Opened += (_, _) => Query.Focus();
        Filter();
    }

    private void Filter()
    {
        // Wszystkie słowa muszą wystąpić w nazwie, w dowolnej kolejności.
        var words = (Query.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = _names.Where(n => words.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        Results.ItemsSource = matches.Take(Limit).ToList();
        Results.SelectedIndex = matches.Count > 0 ? 0 : -1;
        OpenButton.IsEnabled = matches.Count > 0;
        Count.Text = string.Format(Loc.T("search.count"), Math.Min(matches.Count, Limit), matches.Count);
    }

    private void Accept()
    {
        if (Results.SelectedItem is string name) Close(name);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Close(null);
        else if (e.Key == Key.Enter) Accept();
        else if (e.Key == Key.Down && Query.IsFocused) Results.Focus();
    }
}
