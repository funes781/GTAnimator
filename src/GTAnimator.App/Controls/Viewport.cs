using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GTAnimator.Core;

namespace GTAnimator.App.Controls;

/// <summary>3D view: grid, axes, skeleton. Left/middle button: orbit (with Shift: move), wheel: zoom, click: select a joint.</summary>
public sealed partial class Viewport : Control
{
    private const float Near = 0.1f;
    private IBrush Back = null!, JointFill = null!, FpsText = null!;
    private IPen Grid = null!, BonePen = null!, ThinPen = null!;
    private static readonly Color Red = Color.Parse("#B4434E"), Green = Color.Parse("#6E9B2F"), Blue = Color.Parse("#3B74B5");
    private static readonly IPen AxisX = new Pen(new SolidColorBrush(Red), 1.3);
    private static readonly IPen AxisY = new Pen(new SolidColorBrush(Green), 1.3);
    private static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.Parse("#FFA033")), 5, lineCap: PenLineCap.Round);

    private EditorState? _state;
    private float _yaw, _pitch, _distance;
    private Vector2 _pan; // camera shift sideways and up/down, set by Shift + drag
    private bool _showGrid = true, _showBones = true, _dragging;
    private Point _last, _pressed;
    private Point[] _joints = [];
    private readonly MeshRenderer _renderer = new();
    private object? _grounded;
    private Matrix4x4[] _bind = [];
    private float _lift;
    // Frames drawn since the last reading; the reading is refreshed twice a second.
    private readonly System.Diagnostics.Stopwatch _fpsClock = new();
    private int _frames, _fps;

    public Viewport()
    {
        ActualThemeVariantChanged += (_, _) => { LoadPalette(); InvalidateVisual(); };
        ClipToBounds = true;
        Focusable = true;
        ResetCamera();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LoadPalette();
    }

    private bool _showFps;

    /// <summary>The frame counter, on while an animation plays.</summary>
    public bool ShowFps
    {
        get => _showFps;
        set
        {
            if (_showFps == value) return;
            _showFps = value;
            (_frames, _fps) = (0, 0);
            _fpsClock.Restart();
            if (value) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(NextFrame);
            InvalidateVisual();
        }
    }

    // While counting, the view is redrawn on every screen frame, so it shows how fast it can really draw.
    private void NextFrame(TimeSpan time)
    {
        if (!_showFps || TopLevel.GetTopLevel(this) is not { } top) return;
        InvalidateVisual();
        top.RequestAnimationFrame(NextFrame);
    }

    private void LoadPalette()
    {
        Back = Palette.Brush(this, "ViewportBack");
        Grid = new Pen(Palette.Brush(this, "ViewportGrid"));
        BonePen = new Pen(Palette.Brush(this, "BoneBone"), 4, lineCap: PenLineCap.Round);
        ThinPen = new Pen(Palette.Brush(this, "BoneThin"), 1.2);
        JointFill = Palette.Brush(this, "JointFill");
        FpsText = Palette.Brush(this, "MutedText");
    }

    public bool ShowGrid
    {
        get => _showGrid;
        set { _showGrid = value; InvalidateVisual(); }
    }

    public bool ShowBones
    {
        get => _showBones;
        set { _showBones = value; InvalidateVisual(); }
    }

    public void Attach(EditorState state)
    {
        _state = state;
        state.Changed += InvalidateVisual;
    }

    public void ResetCamera()
    {
        (_yaw, _pitch, _distance) = (35, 22, 5);
        _pan = default;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Back, new Rect(Bounds.Size));

        if (_showGrid)
        {
            for (var i = -8; i <= 8; i++)
            {
                if (i == 0) continue;
                var o = i * 0.25f;
                Line(context, Grid, new Vector3(o, -2, 0), new Vector3(o, 2, 0));
                Line(context, Grid, new Vector3(-2, o, 0), new Vector3(2, o, 0));
            }
            Line(context, AxisX, new Vector3(-2, 0, 0), new Vector3(2, 0, 0));
            Line(context, AxisY, new Vector3(0, -2, 0), new Vector3(0, 2, 0));
        }

        DrawCharacter(context);
        DrawGizmo(context);
        if (_showFps) DrawFps(context);
    }

    private void DrawCharacter(DrawingContext context)
    {
        if (_state?.Skeleton is not { } skeleton)
        {
            (_joints, _pose) = ([], []);
            return;
        }

        var model = _state.Model;
        if (_grounded != (object?)model && model is not null || model is null && _grounded != skeleton)
        {
            // A GTA character's root is at the hips, so everything is lifted to make the feet stand on the grid.
            _grounded = (object?)model ?? skeleton;
            _bind = skeleton.World();
            _lift = -(model?.Meshes.SelectMany(m => m.Positions).Min(p => p.Z) ?? _bind.Min(m => m.Translation.Z));
        }

        var pose = _pose = skeleton.World(_state.Clip, _state.Frame);
        _joints = pose.Select(m => Project(ToCamera(m.Translation + new Vector3(0, 0, _lift)))).ToArray();

        if (model is not null)
        {
            var bones = new Matrix4x4[pose.Length];
            for (var i = 0; i < pose.Length; i++)
            {
                Matrix4x4.Invert(_bind[i], out var inverse);
                bones[i] = inverse * pose[i];
            }
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var size = PixelSize.FromSize(Bounds.Size, scale);
            if (size.Width > 0 && size.Height > 0)
            {
                var focal = (float)(Math.Min(Bounds.Width, Bounds.Height) * 1.6 * scale);
                var image = _renderer.Render(model, bones, Camera(), size, focal);
                context.DrawImage(image, new Rect(Bounds.Size));
            }
        }

        if (_showBones || _editBones) DrawBones(context, skeleton, model is not null);
        DrawRings(context);
    }

    /// <summary>The same transform as ToCamera, as a matrix for the rasterizer.</summary>
    private Matrix4x4 Camera()
    {
        var origin = ToCamera(new Vector3(0, 0, _lift));
        Vector3 x = ToCamera(new Vector3(1, 0, _lift)) - origin, y = ToCamera(new Vector3(0, 1, _lift)) - origin,
            z = ToCamera(new Vector3(0, 0, _lift + 1)) - origin;
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, origin.X, origin.Y, origin.Z, 1);
    }

    /// <summary>Bones are thinner over a model so they do not hide it.</summary>
    private void DrawBones(DrawingContext context, Skeleton skeleton, bool thin)
    {
        var radius = thin ? 2 : 4;
        for (var i = 0; i < skeleton.Bones.Count; i++)
        {
            var parent = skeleton.Bones[i].Parent;
            if (parent >= 0)
                context.DrawLine(parent == _state!.SelectedBone ? SelectedPen : thin ? ThinPen : BonePen,
                    _joints[parent], _joints[i]);
        }
        for (var i = 0; i < _joints.Length; i++)
            context.DrawEllipse(i == _state!.SelectedBone ? Brushes.Orange : JointFill, null, _joints[i],
                radius, radius);
    }

    /// <summary>Frames per second in the bottom right corner.</summary>
    private void DrawFps(DrawingContext context)
    {
        _frames++;
        var seconds = _fpsClock.Elapsed.TotalSeconds;
        if (seconds >= 0.5)
        {
            (_fps, _frames) = ((int)Math.Round(_frames / seconds), 0);
            _fpsClock.Restart();
        }
        var text = new FormattedText($"{_fps} FPS", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Typeface.Default, 11, FpsText);
        context.DrawText(text, new Point(Bounds.Width - text.Width - 10, Bounds.Height - text.Height - 8));
    }

    /// <summary>Axis orientation indicator in the top right corner.</summary>
    private void DrawGizmo(DrawingContext context)
    {
        var center = new Point(Bounds.Width - 42, 42);
        (Vector3 Axis, Color Color, string Name)[] axes =
            [(Vector3.UnitX, Red, "X"), (Vector3.UnitY, Green, "Y"), (Vector3.UnitZ, Blue, "Z")];
        foreach (var (axis, color, name) in axes.OrderByDescending(a => Rotate(a.Axis).Depth))
        {
            var v = Rotate(axis);
            var end = center + new Point(v.X * 24, -v.Up * 24);
            var brush = new SolidColorBrush(color);
            context.DrawLine(new Pen(brush, 2), center, end);
            context.DrawEllipse(brush, null, end, 7.5, 7.5);
            var label = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, 10, Brushes.White);
            context.DrawText(label, end - new Point(label.Width / 2, label.Height / 2));
        }
    }

    private (float X, float Depth, float Up) Rotate(Vector3 p)
    {
        var (sinYaw, cosYaw) = MathF.SinCos(_yaw * MathF.PI / 180);
        var (sinPitch, cosPitch) = MathF.SinCos(_pitch * MathF.PI / 180);
        var x = p.X * cosYaw - p.Y * sinYaw;
        var y = p.X * sinYaw + p.Y * cosYaw;
        return (x, y * cosPitch - p.Z * sinPitch, y * sinPitch + p.Z * cosPitch);
    }

    /// <summary>Camera coordinates: X right, Y up, Z into the screen.</summary>
    private Vector3 ToCamera(Vector3 world)
    {
        var (x, depth, up) = Rotate(world - new Vector3(0, 0, 0.9f));
        return new Vector3(x + _pan.X, up + _pan.Y, depth + _distance);
    }

    private Point Project(Vector3 camera)
    {
        var scale = Math.Min(Bounds.Width, Bounds.Height) * 1.6 / Math.Max(Near, camera.Z);
        return new Point(Bounds.Width / 2 + camera.X * scale, Bounds.Height / 2 - camera.Y * scale);
    }

    private void Line(DrawingContext context, IPen pen, Vector3 from, Vector3 to)
    {
        Vector3 a = ToCamera(from), b = ToCamera(to);
        if (a.Z < Near && b.Z < Near) return;
        if (a.Z < Near) a = Vector3.Lerp(a, b, (Near - a.Z) / (b.Z - a.Z));
        if (b.Z < Near) b = Vector3.Lerp(b, a, (Near - b.Z) / (a.Z - b.Z));
        context.DrawLine(pen, Project(a), Project(b));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var properties = e.GetCurrentPoint(this).Properties;
        if (!properties.IsLeftButtonPressed && !properties.IsMiddleButtonPressed) return;
        _last = _pressed = e.GetPosition(this);
        if (properties.IsLeftButtonPressed && TryGrabRing(_pressed))
        {
            e.Pointer.Capture(this);
            return;
        }
        _dragging = true;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_ring >= 0)
        {
            DragRing(e.GetPosition(this));
            return;
        }
        if (!_dragging) return;
        var now = e.GetPosition(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            // The point under the cursor follows it (at the distance of the orbit center).
            var scale = (float)(Math.Min(Bounds.Width, Bounds.Height) * 1.6) / _distance;
            _pan += new Vector2((float)(now.X - _last.X), (float)(_last.Y - now.Y)) / scale;
            _last = now;
            InvalidateVisual();
            return;
        }
        _yaw -= (float)(now.X - _last.X) * 0.5f;
        _pitch = Math.Clamp(_pitch + (float)(now.Y - _last.Y) * 0.4f, -85, 85);
        _last = now;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_ring >= 0)
        {
            _ring = -1;
            e.Pointer.Capture(null);
            InvalidateVisual();
            return;
        }
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);

        var at = e.GetPosition(this);
        if (Distance(at, _pressed) > 4 || _joints.Length == 0) return;
        var closest = Enumerable.Range(0, _joints.Length).Min(i => Distance(_joints[i], at));
        // Helper bones often sit exactly on a main one (elbow, knee); the main SKEL_ bone wins then.
        var nearest = Enumerable.Range(0, _joints.Length).Where(i => Distance(_joints[i], at) <= closest + 4)
            .OrderByDescending(i => _state?.Skeleton?.Bones[i].Name.StartsWith("SKEL_") == true)
            .ThenBy(i => Distance(_joints[i], at)).First();
        if (Distance(_joints[nearest], at) < 14) _state?.Select(nearest);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _distance = Math.Clamp(_distance - (float)e.Delta.Y * 0.35f, 1.5f, 12);
        InvalidateVisual();
        e.Handled = true;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
