using System.Numerics;
using Avalonia;
using Avalonia.Media;

namespace GTAnimator.App.Controls;

/// <summary>Moving the selected bone: three arrows, dragging one shifts the bone along that axis of its parent.</summary>
public sealed partial class Viewport
{
    private bool _moveBones;
    private readonly (Point From, Point To)?[] _arrows = new (Point, Point)?[3];
    // What the drag moves: where each bone was and how to get from the world into its parent's axes.
    private (int Bone, Vector3 Position, Matrix4x4 ToParent)[] _moved = [];
    private Matrix4x4 _arrowSpace;
    private Vector2 _arrowOnScreen;
    private float _arrowLength;

    /// <summary>In edit mode: arrows (move) instead of rings (rotate).</summary>
    public bool MoveBones
    {
        get => _moveBones;
        set { _moveBones = value; ReleaseRing(); InvalidateVisual(); }
    }

    private void DrawArrows(DrawingContext context)
    {
        Array.Clear(_arrows);
        if (!_editBones || !HasSelection) return;

        var bone = _state!.SelectedBone;
        var parent = _state.Skeleton!.Bones[bone].Parent;
        // A position is relative to the parent, so the arrows follow the parent's axes.
        var space = parent < 0 ? Matrix4x4.Identity : _pose[parent];
        var center = _pose[bone].Translation + new Vector3(0, 0, _lift);
        var depth = ToCamera(center).Z;
        if (depth < Near) return;
        // The same size on screen at every zoom level.
        _arrowLength = (float)(75 * depth / (Math.Min(Bounds.Width, Bounds.Height) * 1.6));
        var from = Project(ToCamera(center));

        for (var axis = 0; axis < 3; axis++)
        {
            var to = Project(ToCamera(center + WorldAxis(space, axis) * _arrowLength));
            _arrows[axis] = (from, to);
            var color = axis == _ring ? Colors.Orange : RingColors[axis];
            var brush = new SolidColorBrush(color);
            context.DrawLine(new Pen(brush, axis == _ring ? 4 : 3), from, to);
            context.DrawEllipse(brush, null, to, 6, 6);
        }
    }

    private bool TryGrabArrow(Point at)
    {
        if (!_editBones || !HasSelection) return false;

        var (arrow, distance) = (-1, RingGrab);
        for (var axis = 0; axis < 3; axis++)
        {
            if (_arrows[axis] is not var (from, to) || Distance(from, to) < 8) continue; // points at the viewer
            // The inner part is left free: all three arrows meet at the joint there.
            for (var t = 0.3; t <= 1.0; t += 0.05)
            {
                var near = Distance(from + (to - from) * t, at);
                if (near < distance) (arrow, distance) = (axis, near);
            }
        }
        if (arrow < 0) return false;

        PosingStarted?.Invoke();
        _state!.BeginEdit();
        var bone = _state.SelectedBone;
        _ring = arrow;
        var above = _state.Skeleton!.Bones[bone].Parent;
        _arrowSpace = above < 0 ? Matrix4x4.Identity : _pose[above];
        // A bone hanging on another selected one already moves with it.
        _moved = _state.TopSelection.Select(b =>
        {
            var parent = _state.Skeleton.Bones[b].Parent;
            var toParent = Matrix4x4.Identity;
            if (parent >= 0) Matrix4x4.Invert(_pose[parent], out toParent);
            return (b, _state.PositionOf(b), toParent);
        }).ToArray();
        var (start, end) = _arrows[arrow]!.Value;
        _arrowOnScreen = new Vector2((float)(end.X - start.X), (float)(end.Y - start.Y));
        InvalidateVisual();
        return true;
    }

    private void DragArrow(Point at)
    {
        // How far the pointer went along the arrow, in units of the arrow's length.
        var moved = new Vector2((float)(at.X - _pressed.X), (float)(at.Y - _pressed.Y));
        var lengths = Vector2.Dot(moved, _arrowOnScreen) / _arrowOnScreen.LengthSquared();
        var shift = Vector3.TransformNormal(Unit(_ring) * (lengths * _arrowLength), _arrowSpace);
        foreach (var (bone, position, toParent) in _moved)
            _state!.Clip.SetPosition(bone, _state.CurrentFrame, position + Vector3.TransformNormal(shift, toParent));
        _state!.NotifyEdited();
    }
}
