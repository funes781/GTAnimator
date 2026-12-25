using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GTAnimator.Core;

namespace GTAnimator.App.Controls;

/// <summary>Where the prop is: in a hand of the character or standing beside it.</summary>
public enum PropPlace
{
    RightHand,
    LeftHand,
    Ground,
}

/// <summary>The solid models: the character and the prop.</summary>
public sealed partial class Viewport
{
    // On the ground the prop stands this far to the side of the character.
    private const float PropSide = 0.6f;

    private PropModel? _prop;
    private PropPlace _propPlace;
    private PropAttachment? _attachment;
    private Matrix4x4 _propWorld;
    private uint[]?[]? _highlight;
    private (PedModel? Ped, PropModel? Prop, int PropBone) _sceneOf;
    private IReadOnlyList<Mesh> _scene = [];

    public PropModel? Prop
    {
        get => _prop;
        set { _prop = value; InvalidateVisual(); }
    }

    public PropPlace PropPlace
    {
        get => _propPlace;
        set { _propPlace = value; InvalidateVisual(); }
    }

    /// <summary>An exact place on a bone; it overrides <see cref="PropPlace"/>.</summary>
    public PropAttachment? Attachment
    {
        get => _attachment;
        set { _attachment = value; InvalidateVisual(); }
    }

    /// <summary>Both go through one renderer call, so they hide each other properly.</summary>
    /// <param name="pedBones">Transforms of the character's bones from the rest pose; empty without a character.</param>
    private void DrawModels(DrawingContext context, PedModel? ped, Matrix4x4[] pedBones)
    {
        if (ped is null && _prop is null) return;

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var size = PixelSize.FromSize(Bounds.Size, scale);
        if (size.Width <= 0 || size.Height <= 0) return;

        // The prop is one more rigid "bone" after the character's.
        var propBone = pedBones.Length;
        if (_sceneOf != (ped, _prop, propBone))
        {
            _sceneOf = (ped, _prop, propBone);
            _scene = [.. ped?.Meshes ?? [], .. _prop?.Rigid(propBone) ?? []];
            // The colors that show a selected prop: everything else keeps its own look.
            var own = ped?.Meshes.Count ?? 0;
            _highlight = [.. _scene.Select((m, i) => i < own ? null : Enumerable.Repeat(0xFFA033u, m.Positions.Length).ToArray())];
        }

        if (_prop is not null) _propWorld = Placement(_prop);
        var bones = _prop is null ? pedBones : [.. pedBones, _propWorld];
        var focal = (float)(Math.Min(Bounds.Width, Bounds.Height) * 1.6 * scale);
        var colors = _state?.PropSelected == true ? _highlight : null;
        context.DrawImage(_renderer.Render(_scene, bones, Camera(), size, focal, colors, Settings.Current.ShowTextures),
            new Rect(Bounds.Size));
    }

    /// <summary>Whether a point of the view lies on the prop.</summary>
    private bool HitProp(Point at)
    {
        if (_prop is null) return false;
        foreach (var mesh in _prop.Meshes)
        {
            var points = mesh.Positions
                .Select(p => ToCamera(Vector3.Transform(p, _propWorld) + new Vector3(0, 0, _lift))).ToArray();
            var screen = points.Select(Project).ToArray();
            for (var t = 0; t + 2 < mesh.Triangles.Length; t += 3)
            {
                int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
                if (points[a].Z < Near || points[b].Z < Near || points[c].Z < Near) continue;
                // Inside when the point is on the same side of all three edges.
                double Side(Point from, Point to) => (to.X - from.X) * (at.Y - from.Y) - (to.Y - from.Y) * (at.X - from.X);
                double ab = Side(screen[a], screen[b]), bc = Side(screen[b], screen[c]), ca = Side(screen[c], screen[a]);
                if (ab >= 0 && bc >= 0 && ca >= 0 || ab <= 0 && bc <= 0 && ca <= 0) return true;
            }
        }
        return false;
    }

    private Matrix4x4 Placement(PropModel prop)
    {
        if (_state?.Skeleton is { } skeleton)
        {
            if (_attachment is { } attachment)
                for (var i = 0; i < _pose.Length; i++)
                    if (skeleton.Bones[i].Tag == attachment.BoneTag)
                        return attachment.On(_pose[i]);

            // In a hand the prop's own origin sits on the bone and turns with it, as in the game without an offset.
            if (_attachment is null && _propPlace != PropPlace.Ground &&
                PropAttachment.HandBone(skeleton, _propPlace == PropPlace.RightHand) is var hand and >= 0 && hand < _pose.Length)
                return _pose[hand];
        }

        var (min, max) = prop.Bounds();
        return Matrix4x4.CreateTranslation(PropSide - min.X, -(min.Y + max.Y) / 2, -_lift - min.Z);
    }
}
