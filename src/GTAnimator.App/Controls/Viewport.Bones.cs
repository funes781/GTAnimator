using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using GTAnimator.Core;

namespace GTAnimator.App.Controls;

/// <summary>Drawing and picking bones: helper bones are hidden by default and the bone under the cursor is named.</summary>
public sealed partial class Viewport
{
    private const double PickRadius = 14;
    private static readonly IPen HoverPen = new Pen(new SolidColorBrush(Color.Parse("#FFD84A")), 4, lineCap: PenLineCap.Round);
    private static readonly IBrush LabelBack = new SolidColorBrush(Color.Parse("#E0101010"));

    // Lines and joints of the two sides of the body, by theme resource (see BoneSide).
    private readonly Dictionary<string, (IBrush Joint, IPen Bone, IPen Thin)> _sides = new();

    private void LoadSideColors()
    {
        foreach (var key in new[] { BoneSide.Left, BoneSide.Middle, BoneSide.Right })
        {
            var brush = Palette.Brush(this, key);
            _sides[key] = (brush, new Pen(brush, 4, lineCap: PenLineCap.Round), new Pen(brush, 1.6));
        }
    }

    private (IBrush Joint, IPen Bone, IPen Thin) SideColors(Skeleton skeleton, int bone) =>
        _sides[BoneSide.Resource(skeleton.Bones[bone].Name)];

    private bool _showHelpers;
    private float[] _depths = [];
    private int _hover = -1;
    private Point _pointer;

    /// <summary>Whether helper bones (rolls, IK, facial and so on) are drawn and can be clicked.</summary>
    public bool ShowHelpers
    {
        get => _showHelpers;
        set { _showHelpers = value; _hover = -1; InvalidateVisual(); }
    }

    /// <summary>Only SKEL_ bones are the real body; a skeleton without that naming is shown whole.</summary>
    private bool IsVisibleBone(Skeleton skeleton, int bone) =>
        _showHelpers || _state!.IsSelected(bone) || IsMain(skeleton, bone) || !IsMain(skeleton, 0);

    private static bool IsMain(Skeleton skeleton, int bone) => skeleton.Bones[bone].Name.StartsWith("SKEL_");

    /// <summary>The closest ancestor that is drawn, or -1.</summary>
    private int VisibleParent(Skeleton skeleton, int bone)
    {
        var parent = skeleton.Bones[bone].Parent;
        while (parent >= 0 && !IsVisibleBone(skeleton, parent)) parent = skeleton.Bones[parent].Parent;
        return parent;
    }

    /// <summary>Bones are thinner over a model so they do not hide it.</summary>
    private void DrawBones(DrawingContext context, Skeleton skeleton, bool thin)
    {
        var radius = thin ? 2.5 : 4;
        for (var i = 0; i < skeleton.Bones.Count; i++)
        {
            if (!IsVisibleBone(skeleton, i)) continue;
            var parent = VisibleParent(skeleton, i);
            if (parent < 0) continue;
            // The piece from the middle of the body to a limb (clavicle, thigh) takes the limb's color.
            var middle = BoneSide.Resource(skeleton.Bones[parent].Name) == BoneSide.Middle;
            var colors = SideColors(skeleton, middle ? i : parent);
            var pen = _state!.IsSelected(parent) ? SelectedPen : parent == _hover ? HoverPen : thin ? colors.Thin : colors.Bone;
            context.DrawLine(pen, _joints[parent], _joints[i]);
        }
        for (var i = 0; i < _joints.Length; i++)
        {
            if (!IsVisibleBone(skeleton, i)) continue;
            var (brush, size) = _state!.IsSelected(i) ? (Brushes.Orange, radius + 2)
                : i == _hover ? (HoverPen.Brush!, radius + 2) : (SideColors(skeleton, i).Joint, radius);
            context.DrawEllipse(brush, null, _joints[i], size, size);
        }
    }

    /// <summary>The name of the bone a click would select, next to the cursor.</summary>
    private void DrawHoverName(DrawingContext context)
    {
        if (_state?.Skeleton is not { } skeleton || _hover < 0 || _hover >= skeleton.Bones.Count) return;
        var text = new FormattedText(skeleton.Bones[_hover].Name, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
        var at = _pointer + new Point(16, 12);
        context.DrawRectangle(LabelBack, null, new RoundedRect(new Rect(at, new Size(text.Width + 12, text.Height + 6)), 4));
        context.DrawText(text, at + new Point(6, 3));
    }

    /// <summary>The bone at a point: of those lying on top of each other, the one closest to the camera.</summary>
    private int Pick(Point at)
    {
        if (_state?.Skeleton is not { } skeleton || _joints.Length != skeleton.Bones.Count ||
            !(_showBones || _editBones)) return -1;
        var near = Enumerable.Range(0, _joints.Length)
            .Where(i => IsVisibleBone(skeleton, i) && Distance(_joints[i], at) < PickRadius).ToList();
        if (near.Count == 0) return -1;
        var closest = near.Min(i => Distance(_joints[i], at));
        return near.Where(i => Distance(_joints[i], at) <= closest + 4)
            .OrderByDescending(i => IsMain(skeleton, i))
            .ThenBy(i => _depths[i]).First();
    }

    private void Hover(Point at)
    {
        _pointer = at;
        var bone = Pick(at);
        if (bone == _hover && bone < 0) return;
        _hover = bone;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover < 0) return;
        _hover = -1;
        InvalidateVisual();
    }
}
