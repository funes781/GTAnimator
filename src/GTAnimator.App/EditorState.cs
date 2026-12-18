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

    public event Action? Changed;
    public event Action? SelectionChanged;

    public void Load(Skeleton skeleton, AnimationClip clip, PedModel? model = null)
    {
        Skeleton = skeleton;
        Model = model;
        Clip = clip;
        Frame = 0;
        SelectedBone = -1;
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
}
