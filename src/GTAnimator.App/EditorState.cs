using System.Numerics;
using GTAnimator.Core;

namespace GTAnimator.App;

/// <summary>Shared editor state. The skeleton is empty until an animation is loaded.</summary>
public sealed class EditorState
{
    public Skeleton? Skeleton { get; private set; }
    public PedModel? Model { get; private set; }
    public AnimationClip Clip { get; private set; } = new("", frameCount: 250, framesPerSecond: 30);
    public float Frame { get; private set; }
    public int CurrentFrame => (int)MathF.Round(Frame);
    // Selected bones in the order of clicking.
    private readonly List<int> _selection = [];

    public IReadOnlyList<int> Selection => _selection;

    /// <summary>The bone clicked last: its values are shown and it carries the rings and arrows. -1 = none.</summary>
    public int SelectedBone => _selection.Count > 0 ? _selection[^1] : -1;

    public bool IsSelected(int bone) => _selection.Contains(bone);

    /// <summary>The prop is what is selected; bones and the prop are never selected together.</summary>
    public bool PropSelected { get; private set; }

    public void SelectProp(bool selected)
    {
        if (PropSelected == selected) return;
        PropSelected = selected;
        if (selected) _selection.Clear();
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>The selected bones that do not hang on another selected one.</summary>
    public IEnumerable<int> TopSelection => _selection.Where(bone =>
    {
        for (var at = Skeleton!.Bones[bone].Parent; at >= 0; at = Skeleton.Bones[at].Parent)
            if (IsSelected(at)) return false;
        return true;
    });

    public Quaternion RotationOf(int bone) => Clip.Rotation(bone, Frame) ?? Skeleton!.Bones[bone].Rotation;

    public Vector3 PositionOf(int bone) => Clip.Position(bone, Frame) ?? Skeleton!.Bones[bone].Offset;

    // Undo history of the edits made to the clip, as whole copies of it.
    private const int HistoryLimit = 100;
    private readonly List<AnimationClip> _undo = [], _redo = [];
    private AnimationClip? _beforeEdit;

    public event Action? Changed;
    public event Action? SelectionChanged;

    public void Load(Skeleton skeleton, AnimationClip clip, PedModel? model = null)
    {
        Skeleton = skeleton;
        Model = model;
        Clip = clip;
        Frame = 0;
        _selection.Clear();
        PropSelected = false;
        // Another clip or skeleton: the old history does not apply to it.
        _undo.Clear();
        _redo.Clear();
        _beforeEdit = null;
        Changed?.Invoke();
    }

    public void Seek(float frame)
    {
        Frame = Math.Clamp(frame, 0, Clip.FrameCount - 1);
        Changed?.Invoke();
    }

    public void Select(int bone)
    {
        if (bone >= 0) SetSelection([bone]);
    }

    /// <summary>Adds a bone to the selection or takes it out (Ctrl + click).</summary>
    public void Toggle(int bone)
    {
        if (bone >= 0) SetSelection(IsSelected(bone) ? _selection.Where(b => b != bone) : _selection.Append(bone));
    }

    public void SetSelection(IEnumerable<int> bones)
    {
        var next = bones.Distinct().ToList();
        if (next.SequenceEqual(_selection)) return;
        if (next.Count > 0) PropSelected = false;
        _selection.Clear();
        _selection.AddRange(next);
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>Swaps the clip (undo, loading a project); the playhead stays where it was.</summary>
    public void ReplaceClip(AnimationClip clip)
    {
        Clip = clip;
        Frame = Math.Clamp(Frame, 0, clip.FrameCount - 1);
        Changed?.Invoke();
    }

    public void NotifyEdited() => Changed?.Invoke();

    /// <summary>Call before changing keys; everything until CommitEdit is one undo step (a whole drag, say).</summary>
    public void BeginEdit() => _beforeEdit ??= Clip.Clone();

    public void CommitEdit()
    {
        if (_beforeEdit is { } before && !Clip.SameKeys(before))
        {
            _undo.Add(before);
            if (_undo.Count > HistoryLimit) _undo.RemoveAt(0);
            _redo.Clear();
        }
        _beforeEdit = null;
    }

    public void Undo() => Step(_undo, _redo);

    public void Redo() => Step(_redo, _undo);

    private void Step(List<AnimationClip> from, List<AnimationClip> to)
    {
        CommitEdit();
        if (from.Count == 0) return;
        to.Add(Clip.Clone());
        var target = from[^1];
        from.RemoveAt(from.Count - 1);
        ReplaceClip(target);
    }
}
