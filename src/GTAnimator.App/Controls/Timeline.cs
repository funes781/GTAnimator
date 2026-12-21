using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace GTAnimator.App.Controls;

/// <summary>Timeline: frame ruler, key tracks and a draggable playhead.</summary>
public sealed class Timeline : Control
{
    private const double Labels = 160, Ruler = 22, Row = 20, Edge = 20;
    private IBrush Back = null!, RulerBack = null!, LabelBack = null!, Selected = null!, Text = null!, Key = null!;
    private IBrush Head = null!;
    private static readonly IBrush KeySelected = new SolidColorBrush(Color.Parse("#FFA033"));
    private IPen Line = null!, Playhead = null!;

    private EditorState? _state;
    private bool _scrubbing;

    public Timeline() => ActualThemeVariantChanged += (_, _) => { LoadPalette(); InvalidateVisual(); };

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LoadPalette();
    }

    private void LoadPalette()
    {
        Back = Palette.Brush(this, "TimelineBack");
        RulerBack = Palette.Brush(this, "TimelineRuler");
        LabelBack = Palette.Brush(this, "TimelineLabel");
        Selected = Palette.Brush(this, "TimelineSelected");
        Text = Palette.Brush(this, "TimelineText");
        Key = Palette.Brush(this, "TimelineKey");
        Head = new SolidColorBrush(Color.Parse("#4772B3"));
        Line = new Pen(Palette.Brush(this, "TimelineLine"));
        Playhead = new Pen(Head, 1.5);
    }

    public void Attach(EditorState state)
    {
        _state = state;
        state.Changed += () => { InvalidateMeasure(); InvalidateVisual(); };
    }

    private List<int> Rows()
    {
        if (_state?.Skeleton is null) return [];
        var rows = _state.Clip.AnimatedBones.ToList();
        rows.AddRange(_state.Selection.Where(bone => !rows.Contains(bone)).ToList());
        rows.Sort();
        return rows;
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, Ruler + Rows().Count * Row);

    private double Span => Math.Max(1, Bounds.Width - Labels - 2 * Edge);

    private double X(double frame) => Labels + Edge + frame / (_state!.Clip.FrameCount - 1) * Span;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Back, new Rect(Bounds.Size));
        context.FillRectangle(RulerBack, new Rect(0, 0, Bounds.Width, Ruler));
        context.FillRectangle(LabelBack, new Rect(0, 0, Labels, Bounds.Height));
        if (_state is null) return;

        var last = _state.Clip.FrameCount - 1;
        var step = new[] { 5, 10, 20, 50, 100 }.FirstOrDefault(s => Span / last * s >= 45, 200);
        for (var f = 0; f <= last; f += step)
        {
            context.DrawLine(Line, new Point(X(f), Ruler), new Point(X(f), Bounds.Height));
            var number = Format(f.ToString(), Text);
            context.DrawText(number, new Point(X(f) - number.Width / 2, 4));
        }

        var rows = Rows();
        for (var i = 0; i < rows.Count; i++)
        {
            var bone = rows[i];
            var top = Ruler + i * Row;
            var selected = _state.IsSelected(bone);
            if (selected) context.FillRectangle(Selected, new Rect(0, top, Labels, Row));
            context.DrawText(Format(_state.Skeleton!.Bones[bone].Name, Text), new Point(8, top + 3));
            context.DrawLine(Line, new Point(0, top + Row), new Point(Bounds.Width, top + Row));

            var brush = selected ? KeySelected : Key;
            var keys = _state.Clip.KeyFrames(bone);
            // Dense keys (e.g. a loaded animation) would blur into a blob, so neighbouring ones are drawn as a bar.
            if (Span / last < 10)
            {
                for (var k = 0; k < keys.Count; k++)
                {
                    var from = keys[k];
                    while (k + 1 < keys.Count && keys[k + 1] == keys[k] + 1) k++;
                    context.FillRectangle(brush, new Rect(X(from) - 2, top + Row / 2 - 3, X(keys[k]) - X(from) + 4, 6), 2);
                }
                continue;
            }

            foreach (var key in keys)
            {
                using var move = context.PushTransform(Matrix.CreateTranslation(X(key), top + Row / 2));
                using var turn = context.PushTransform(Matrix.CreateRotation(Math.PI / 4));
                context.FillRectangle(brush, new Rect(-3.5, -3.5, 7, 7), 1);
            }
        }

        var x = X(_state.Frame);
        context.DrawLine(Playhead, new Point(x, Ruler), new Point(x, Bounds.Height));
        var current = Format(_state.CurrentFrame.ToString(), Brushes.White);
        var width = Math.Max(24, current.Width + 10);
        context.FillRectangle(Head, new Rect(x - width / 2, 2, width, 18), 4);
        context.DrawText(current, new Point(x - current.Width / 2, 4));
    }

    private static FormattedText Format(string text, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, brush);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_state is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var at = e.GetPosition(this);
        if (at.X < Labels)
        {
            var rows = Rows();
            var row = (int)((at.Y - Ruler) / Row);
            if (at.Y < Ruler || row >= rows.Count) return;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) _state.Toggle(rows[row]);
            else _state.Select(rows[row]);
            return;
        }
        _scrubbing = true;
        e.Pointer.Capture(this);
        Scrub(at.X);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_scrubbing) Scrub(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _scrubbing = false;
        e.Pointer.Capture(null);
    }

    private void Scrub(double x) =>
        _state!.Seek((float)Math.Round((x - Labels - Edge) / Span * (_state.Clip.FrameCount - 1)));
}
