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
    public int SelectedBone { get; private set; } = -1;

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
        SelectedBone = -1;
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
        if (bone == SelectedBone || bone < 0) return;
        SelectedBone = bone;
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
