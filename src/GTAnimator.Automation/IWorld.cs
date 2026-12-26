using GTAnimator.Core;

namespace GTAnimator.Automation;

/// <summary>
/// What the tools work on: the open ped and animation. The desktop app implements it on top of the window
/// (so every change is visible live); <see cref="HeadlessWorld"/> implements it without any user interface.
/// </summary>
public interface IWorld
{
    /// <summary>"live" when the desktop app is driven, "headless" otherwise.</summary>
    string Mode { get; }

    Skeleton? Skeleton { get; }
    AnimationClip Clip { get; }
    string? PedName { get; }

    /// <summary>The mesh of the loaded ped, for pictures; null when only the skeleton is known.</summary>
    PedModel? Model { get; }

    /// <summary>The dictionary or file the clip came from, if any.</summary>
    string? Source { get; }

    int CurrentFrame { get; }
    int SelectedBone { get; }

    Task<IReadOnlyList<string>> PedNames();
    Task<IReadOnlyList<string>> AnimationNames();

    /// <summary>Clip names inside the loaded dictionary (empty when none is loaded).</summary>
    IReadOnlyList<string> Clips { get; }

    Task LoadPed(string name);

    /// <summary>The object the ped holds, if any.</summary>
    PropModel? Prop { get; }

    /// <summary>How the prop sits on the ped; null when it is placed the default way.</summary>
    PropAttachment? Attachment { get; }

    Task<IReadOnlyList<string>> PropNames();

    /// <summary>Loads a prop from the game by name, or a .ydr / .ydr.xml file.</summary>
    Task LoadProp(string nameOrPath);

    void AttachProp(PropAttachment attachment);
    void RemoveProp();

    /// <summary>Loads a dictionary from the game (name without .ycd) or a .ycd / .ycd.xml file path.</summary>
    Task LoadAnimation(string dictionaryOrPath, string? clip);

    /// <summary>An empty animation on the current skeleton (or the default ped skeleton).</summary>
    Task NewAnimation(string name, int frames, int framesPerSecond);

    /// <summary>Swaps the edited clip (undo, redo, loading a project) while keeping the skeleton.</summary>
    void ReplaceClip(AnimationClip clip);

    /// <summary>Tells the interface that the clip changed in place.</summary>
    void NotifyEdited();

    void Seek(int frame);
    void Select(int bone);
}
