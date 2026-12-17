using System.Numerics;
using GTAnimator.Core;
using GTAnimator.Formats.Gta;

namespace GTAnimator.Formats;

/// <summary>Animation dictionary (.ycd or .ycd.xml): the clip list and loading clips onto a given skeleton.</summary>
public sealed class AnimationFile
{
    private const byte PositionTrack = 0, RotationTrack = 1;
    private readonly Dictionary<string, ClipData> _clips;

    private AnimationFile(string name, List<ClipData> clips)
    {
        Name = name;
        _clips = clips.GroupBy(c => ShortName(c.Name), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First());
        if (_clips.Count == 0) throw new InvalidDataException($"{name}: no animation clips found.");
        Clips = _clips.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string Name { get; }
    public IReadOnlyList<string> Clips { get; }

    public static AnimationFile Open(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            ? new AnimationFile(name, YcdXmlReader.Read(path))
            : FromResource(name, Resource.FromLooseFile(File.ReadAllBytes(path)));
    }

    internal static AnimationFile FromResource(string name, Resource resource) =>
        new(name, YcdBinary.Read(resource));

    /// <summary>"pack:/name.clip" -> "name".</summary>
    private static string ShortName(string name)
    {
        name = name[(name.Replace('\\', '/').LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    /// <summary>Samples the clip frame by frame; every frame becomes a key.</summary>
    public AnimationClip Load(string clipName, Skeleton skeleton)
    {
        // A single frame is a valid "animation": a static pose.
        var parts = _clips[clipName].Parts.Where(p => p.Animation.Frames > 0).ToList();
        if (parts.Count == 0) throw new InvalidDataException($"{clipName}: the clip has no frames.");

        var main = parts[0];
        var framesPerSecond = main.Animation is { Frames: > 1, Duration: > 0 }
            ? Math.Max(1, (int)MathF.Round((main.Animation.Frames - 1) / main.Animation.Duration))
            : 30;
        var end = main.End > main.Start ? main.End : main.Animation.Duration;
        var frameCount = Math.Max(2, (int)MathF.Round((end - main.Start) * framesPerSecond) + 1);
        var clip = new AnimationClip(clipName, frameCount, framesPerSecond);

        var bones = new Dictionary<ushort, int>();
        for (var i = 0; i < skeleton.Bones.Count; i++) bones[skeleton.Bones[i].Tag] = i;

        foreach (var (animation, start, _) in parts)
        {
            for (var track = 0; track < animation.Tracks.Length; track++)
            {
                var (tag, kind) = animation.Tracks[track];
                if (kind is not (PositionTrack or RotationTrack) || !bones.TryGetValue(tag, out var bone)) continue;

                for (var frame = 0; frame < frameCount; frame++)
                {
                    var time = start + frame / (float)framesPerSecond;
                    var at = animation.Duration <= 0 ? 0 : Math.Clamp((int)MathF.Round(time / animation.Duration * (animation.Frames - 1)),
                        0, animation.Frames - 1);
                    var v = animation.Evaluate(track, at);
                    if (kind == RotationTrack)
                        clip.SetRotation(bone, frame, Quaternion.Normalize(new Quaternion(v.X, v.Y, v.Z, v.W)));
                    else
                        clip.SetPosition(bone, frame, new Vector3(v.X, v.Y, v.Z));
                }
            }
        }
        return clip;
    }
}
