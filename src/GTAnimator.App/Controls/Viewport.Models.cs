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
    // Bone tags of the hands: the point the game attaches props to, then the hand itself for skeletons without it.
    private static readonly ushort[] RightHand = [28422, 57005], LeftHand = [60309, 18905];

    // On the ground the prop stands this far to the side of the character.
    private const float PropSide = 0.6f;

    private PropModel? _prop;
    private PropPlace _propPlace;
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
            _scene = [.. ped?.Meshes ?? [], .. _prop?.Meshes.Select(m => Rigid(m, propBone)) ?? []];
        }

        var bones = _prop is null ? pedBones : [.. pedBones, Placement(_prop)];
        var focal = (float)(Math.Min(Bounds.Width, Bounds.Height) * 1.6 * scale);
        context.DrawImage(_renderer.Render(_scene, bones, Camera(), size, focal), new Rect(Bounds.Size));
    }

    private static Mesh Rigid(Mesh mesh, int bone)
    {
        var bones = new int[mesh.Positions.Length * 4];
        var weights = new float[mesh.Positions.Length * 4];
        for (var v = 0; v < mesh.Positions.Length; v++)
            (bones[v * 4], weights[v * 4]) = (bone, 1);
        return mesh with { Bones = bones, Weights = weights };
    }

    private Matrix4x4 Placement(PropModel prop)
    {
        // In a hand the prop's own origin sits on the bone and turns with it, as in the game without an offset.
        if (_propPlace != PropPlace.Ground && _state?.Skeleton is { } skeleton)
            foreach (var tag in _propPlace == PropPlace.RightHand ? RightHand : LeftHand)
                for (var i = 0; i < _pose.Length; i++)
                    if (skeleton.Bones[i].Tag == tag)
                        return _pose[i];

        var points = prop.Meshes.SelectMany(m => m.Positions);
        var min = points.Aggregate(Vector3.Min);
        var max = points.Aggregate(Vector3.Max);
        return Matrix4x4.CreateTranslation(PropSide - min.X, -(min.Y + max.Y) / 2, -_lift - min.Z);
    }
}
