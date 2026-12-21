using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace GTAnimator.App.Controls;

/// <summary>Posing on the model: three rings around the selected bone, dragging one rotates it around that bone axis.</summary>
public sealed partial class Viewport
{
    private const int RingSegments = 64;
    private const double RingGrab = 8; // how close (in pixels) the pointer has to be to grab a ring

    private static readonly Color[] RingColors = [Red, Green, Blue];

    private bool _editBones;
    private Matrix4x4[] _pose = [];
    private readonly Point[][] _rings = new Point[3][];
    private int _ring = -1; // the dragged ring (0 X, 1 Y, 2 Z)
    private float _angle, _direction;
    private double _pointerAngle;
    private (int Bone, Quaternion Rotation)[] _startRotations = [];

    /// <summary>Raised when a ring is grabbed; playback has to stop before the bone is changed.</summary>
    public event Action? PosingStarted;

    public bool EditBones
    {
        get => _editBones;
        set { _editBones = value; _ring = -1; InvalidateVisual(); }
    }

    private bool HasSelection => _state is { SelectedBone: >= 0 } && _state.SelectedBone < _pose.Length;

    private void DrawRings(DrawingContext context)
    {
        Array.Clear(_rings);
        if (!_editBones || !HasSelection) return;

        var world = _pose[_state!.SelectedBone];
        var center = world.Translation + new Vector3(0, 0, _lift);
        var depth = ToCamera(center).Z;
        if (depth < Near) return;
        // The same size on screen at every zoom level.
        var radius = (float)(55 * depth / (Math.Min(Bounds.Width, Bounds.Height) * 1.6));

        for (var axis = 0; axis < 3; axis++)
        {
            var u = WorldAxis(world, (axis + 1) % 3);
            var v = WorldAxis(world, (axis + 2) % 3);
            var points = new Point[RingSegments + 1];
            for (var i = 0; i <= RingSegments; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / RingSegments);
                points[i] = Project(ToCamera(center + (u * cos + v * sin) * radius));
            }
            _rings[axis] = points;

            var pen = new Pen(new SolidColorBrush(axis == _ring ? Colors.Orange : RingColors[axis]), axis == _ring ? 4 : 2.5);
            for (var i = 0; i < RingSegments; i++) context.DrawLine(pen, points[i], points[i + 1]);
        }
    }

    private static Vector3 Unit(int axis) => axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;

    private static Vector3 WorldAxis(Matrix4x4 bone, int axis) => Vector3.Normalize(Vector3.TransformNormal(Unit(axis), bone));

    private bool TryGrabRing(Point at)
    {
        if (!_editBones || !HasSelection) return false;

        var (ring, distance) = (-1, RingGrab);
        for (var axis = 0; axis < 3; axis++)
        {
            if (_rings[axis] is not { } points) continue;
            var nearest = points.Min(p => Distance(p, at));
            if (nearest < distance) (ring, distance) = (axis, nearest);
        }
        if (ring < 0) return false;

        PosingStarted?.Invoke();
        _state!.BeginEdit();
        var bone = _state!.SelectedBone;
        var world = _pose[bone];
        _ring = ring;
        _angle = 0;
        _startRotations = _state.Selection.Select(b => (b, _state.RotationOf(b))).ToArray();
        // An axis pointing at the viewer turns the same way as the pointer goes around; one pointing away, the opposite way.
        _direction = Rotate(WorldAxis(world, ring)).Depth < 0 ? -1 : 1;
        _pointerAngle = PointerAngle(at);
        InvalidateVisual();
        return true;
    }

    /// <summary>The drag is over; all of it is one undo step.</summary>
    private void ReleaseRing()
    {
        if (_ring < 0) return;
        _ring = -1;
        _state!.CommitEdit();
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        ReleaseRing();
    }

    /// <summary>Angle of the pointer around the selected joint, clockwise on screen.</summary>
    private double PointerAngle(Point at)
    {
        var center = _joints[_state!.SelectedBone];
        return Math.Atan2(at.Y - center.Y, at.X - center.X);
    }

    private void DragRing(Point at)
    {
        var now = PointerAngle(at);
        _angle += (float)Math.IEEERemainder(now - _pointerAngle, Math.Tau) * _direction;
        _pointerAngle = now;

        var turn = Quaternion.CreateFromAxisAngle(Unit(_ring), _angle);
        // First the turn in bone space, then the rotation the bone had before. Every selected bone turns the same way.
        foreach (var (bone, start) in _startRotations)
            _state!.Clip.SetRotation(bone, _state.CurrentFrame,
                Quaternion.Normalize(Quaternion.Concatenate(turn, start)));
        _state!.NotifyEdited();
    }
}
