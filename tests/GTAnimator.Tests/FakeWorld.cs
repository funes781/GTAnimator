using System.Numerics;
using GTAnimator.Automation;
using GTAnimator.Core;

namespace GTAnimator.Tests;

/// <summary>A small arm-like skeleton with deliberately awkward rest rotations, and a world that needs no game.</summary>
public sealed class FakeWorld : IWorld
{
    public const int Root = 0, Shoulder = 1, Arm = 2, Hand = 3;

    public FakeWorld()
    {
        Skeleton = new Skeleton(
        [
            new Bone("SKEL_ROOT", 0, -1, Vector3.Zero, Quaternion.Identity),
            new Bone("SKEL_R_Clavicle", 10, 0, new Vector3(0.2f, 0.1f, 0.3f), Angles.ToQuaternion(new Vector3(10, 20, 30))),
            new Bone("SKEL_R_UpperArm", 11, 1, new Vector3(0.3f, 0, 0), Angles.ToQuaternion(new Vector3(-15, 40, 5))),
            new Bone("SKEL_R_Hand", 12, 2, new Vector3(0.25f, 0, 0), Quaternion.Identity),
            new Bone("SKEL_L_UpperArm", 13, 0, new Vector3(-0.3f, 0, 0), Quaternion.Identity),
        ]);
    }

    public string Mode => "fake";
    public Skeleton? Skeleton { get; }
    public AnimationClip Clip { get; private set; } = new("test", 31, 30);
    public string? PedName => null;
    public PedModel? Model => null;
    public PropModel? Prop => null;
    public PropAttachment? Attachment => null;
    public Task<IReadOnlyList<string>> PropNames() => Task.FromResult<IReadOnlyList<string>>([]);
    public Task LoadProp(string nameOrPath) => Task.CompletedTask;

    public void AttachProp(PropAttachment attachment)
    {
    }

    public void RemoveProp()
    {
    }
    public string? Source => null;
    public int CurrentFrame { get; private set; }
    public int SelectedBone { get; private set; } = -1;
    public IReadOnlyList<string> Clips => [];
    public int Edits { get; private set; }

    public Task<IReadOnlyList<string>> PedNames() => Task.FromResult<IReadOnlyList<string>>(["a_m_y_test", "s_m_y_cop_01"]);

    public Task<IReadOnlyList<string>> AnimationNames() => Task.FromResult<IReadOnlyList<string>>(["dance@a", "dance@b", "sit"]);

    public Task LoadPed(string name) => Task.CompletedTask;

    public Task LoadAnimation(string dictionaryOrPath, string? clip) => Task.CompletedTask;

    public Task NewAnimation(string name, int frames, int framesPerSecond)
    {
        Clip = new AnimationClip(name, frames, framesPerSecond);
        return Task.CompletedTask;
    }

    public void ReplaceClip(AnimationClip clip) => Clip = clip;

    public void NotifyEdited() => Edits++;

    public void Seek(int frame) => CurrentFrame = frame;

    public void Select(int bone) => SelectedBone = bone;
}
