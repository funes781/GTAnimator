using System.Numerics;
using Avalonia.Controls;
using GTAnimator.App.Controls;
using GTAnimator.Core;

namespace GTAnimator.App;

/// <summary>The prop in the Properties panel: select it, see where it hangs, move it or take it away.</summary>
public partial class MainWindow
{
    private bool _refreshingProp;

    private void SetUpPropPanel()
    {
        PropList.SelectionChanged += (_, _) =>
        {
            if (!_refreshingProp) _state.SelectProp(PropList.SelectedIndex >= 0);
        };
        DeleteProp.Click += (_, _) => UseProp(null);
        foreach (var box in new[] { PropX, PropY, PropZ, PropRotationX, PropRotationY, PropRotationZ })
            box.ValueChanged += (_, _) =>
            {
                if (!_refreshingProp) WritePropOffset();
            };
    }

    /// <summary>The bone the prop follows, or -1 when it stands on the ground.</summary>
    private int PropBone()
    {
        if (_state.Skeleton is not { } skeleton) return -1;
        if (View.Attachment is { } attachment)
            return Enumerable.Range(0, skeleton.Bones.Count)
                .FirstOrDefault(i => skeleton.Bones[i].Tag == attachment.BoneTag, -1);
        return View.PropPlace == PropPlace.Ground
            ? -1
            : PropAttachment.HandBone(skeleton, View.PropPlace == PropPlace.RightHand);
    }

    private void RefreshProp()
    {
        var prop = View.Prop;
        PropSection.IsVisible = prop is not null;
        NoSkeleton.IsVisible = _state.Skeleton is null && prop is null;
        RemoveProp.IsEnabled = prop is not null;
        if (prop is null) return;

        _refreshingProp = true;
        if (PropList.Items.Count != 1 || !Equals(PropList.Items[0], prop.Name))
        {
            PropList.Items.Clear();
            PropList.Items.Add(prop.Name);
        }
        PropList.SelectedIndex = _state.PropSelected ? 0 : -1;
        PropDetails.IsVisible = _state.PropSelected;
        var bone = PropBone();
        PropBoneText.Text = bone >= 0
            ? $"{Loc.T("panel.prop.bone")}: {_state.Skeleton!.Bones[bone].Name}"
            : Loc.T("prop.ground");
        PropOffset.IsVisible = bone >= 0;

        var position = View.Attachment?.Position ?? Vector3.Zero;
        var rotation = View.Attachment is { } a ? Angles.FromQuaternion(a.Rotation) : Vector3.Zero;
        (PropX.Value, PropY.Value, PropZ.Value) = (Shown(position.X, 3), Shown(position.Y, 3), Shown(position.Z, 3));
        (PropRotationX.Value, PropRotationY.Value, PropRotationZ.Value) =
            (Shown(rotation.X, 1), Shown(rotation.Y, 1), Shown(rotation.Z, 1));
        _refreshingProp = false;

        static decimal Shown(float value, int digits) => (decimal)MathF.Round(value, digits);
    }

    /// <summary>The fields are the offset from the bone, the same numbers an attach in the game takes.</summary>
    private void WritePropOffset()
    {
        var bone = PropBone();
        if (bone < 0) return;
        var position = new Vector3((float)(PropX.Value ?? 0), (float)(PropY.Value ?? 0), (float)(PropZ.Value ?? 0));
        var rotation = new Vector3((float)(PropRotationX.Value ?? 0), (float)(PropRotationY.Value ?? 0),
            (float)(PropRotationZ.Value ?? 0));
        View.Attachment = new PropAttachment(_state.Skeleton!.Bones[bone].Tag, position, Angles.ToQuaternion(rotation));
    }
}
