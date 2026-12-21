using System.Numerics;

namespace GTAnimator.Core;

/// <summary>Animation: per bone, rotation keys and (optionally) position keys relative to the parent.</summary>
public sealed class AnimationClip(string name, int frameCount, int framesPerSecond)
{
    private readonly Dictionary<int, SortedList<int, Quaternion>> _rotations = new();
    private readonly Dictionary<int, SortedList<int, Vector3>> _positions = new();

    public string Name { get; } = name;
    public int FrameCount { get; } = frameCount;
    public int FramesPerSecond { get; } = framesPerSecond;

    public IEnumerable<int> AnimatedBones => _rotations.Keys.Union(_positions.Keys).Order();

    public IList<int> KeyFrames(int bone) =>
        _rotations.TryGetValue(bone, out var rotations)
            ? _positions.TryGetValue(bone, out var both) ? rotations.Keys.Union(both.Keys).Order().ToList() : rotations.Keys
            : _positions.TryGetValue(bone, out var positions) ? positions.Keys : [];

    /// <summary>A copy of the clip with bones renumbered for another skeleton; bones without a match are dropped.</summary>
    public AnimationClip Remap(Skeleton from, Skeleton to)
    {
        var byTag = new Dictionary<ushort, int>();
        for (var i = 0; i < to.Bones.Count; i++) byTag[to.Bones[i].Tag] = i;

        var result = new AnimationClip(Name, FrameCount, FramesPerSecond);
        foreach (var (bone, track) in _rotations)
            if (byTag.TryGetValue(from.Bones[bone].Tag, out var target)) result._rotations[target] = track;
        foreach (var (bone, track) in _positions)
            if (byTag.TryGetValue(from.Bones[bone].Tag, out var target)) result._positions[target] = track;
        return result;
    }

    public IReadOnlyList<KeyValuePair<int, Quaternion>> RotationKeys(int bone) =>
        _rotations.TryGetValue(bone, out var track) ? track.ToList() : [];

    public IReadOnlyList<KeyValuePair<int, Vector3>> PositionKeys(int bone) =>
        _positions.TryGetValue(bone, out var track) ? track.ToList() : [];

    /// <summary>Whether both clips have exactly the same keys.</summary>
    public bool SameKeys(AnimationClip other) => Same(_rotations, other._rotations) && Same(_positions, other._positions);

    private static bool Same<T>(Dictionary<int, SortedList<int, T>> a, Dictionary<int, SortedList<int, T>> b) =>
        a.Count == b.Count && a.All(t => b.TryGetValue(t.Key, out var other) && t.Value.SequenceEqual(other));

    /// <summary>An independent copy: editing it leaves this clip untouched.</summary>
    public AnimationClip Clone()
    {
        var copy = new AnimationClip(Name, FrameCount, FramesPerSecond);
        foreach (var (bone, track) in _rotations) copy._rotations[bone] = new SortedList<int, Quaternion>(track);
        foreach (var (bone, track) in _positions) copy._positions[bone] = new SortedList<int, Vector3>(track);
        return copy;
    }

    public bool HasKey(int bone, int frame) =>
        _rotations.TryGetValue(bone, out var rotations) && rotations.ContainsKey(frame) ||
        _positions.TryGetValue(bone, out var positions) && positions.ContainsKey(frame);

    public void SetRotation(int bone, int frame, Quaternion rotation) => Set(_rotations, bone, frame, rotation);

    public void SetPosition(int bone, int frame, Vector3 position) => Set(_positions, bone, frame, position);

    public void RemoveKey(int bone, int frame)
    {
        if (_rotations.TryGetValue(bone, out var rotations) && rotations.Remove(frame) && rotations.Count == 0)
            _rotations.Remove(bone);
        if (_positions.TryGetValue(bone, out var positions) && positions.Remove(frame) && positions.Count == 0)
            _positions.Remove(bone);
    }

    /// <summary>Null when the bone has no rotation keys (the rest pose applies).</summary>
    public Quaternion? Rotation(int bone, float frame) =>
        _rotations.TryGetValue(bone, out var track) ? Sample(track, frame, Quaternion.Slerp) : null;

    public Vector3? Position(int bone, float frame) =>
        _positions.TryGetValue(bone, out var track) ? Sample(track, frame, Vector3.Lerp) : null;

    private void Set<T>(Dictionary<int, SortedList<int, T>> tracks, int bone, int frame, T value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frame, FrameCount);
        if (!tracks.TryGetValue(bone, out var track)) tracks[bone] = track = new SortedList<int, T>();
        track[frame] = value;
    }

    private static T Sample<T>(SortedList<int, T> track, float frame, Func<T, T, float, T> blend)
    {
        var keys = track.Keys;
        if (frame <= keys[0]) return track.Values[0];
        if (frame >= keys[^1]) return track.Values[^1];

        int low = 0, high = keys.Count - 1;
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            if (keys[middle] <= frame) low = middle;
            else high = middle;
        }
        return blend(track.Values[low], track.Values[high], (frame - keys[low]) / (keys[high] - keys[low]));
    }
}
