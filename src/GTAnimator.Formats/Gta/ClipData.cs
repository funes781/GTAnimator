using System.Numerics;

namespace GTAnimator.Formats.Gta;

/// <summary>Słownik animacji niezależnie od tego, czy przyszedł z .ycd czy z XML.</summary>
internal sealed record ClipData(string Name, IReadOnlyList<ClipPart> Parts);

internal sealed record ClipPart(AnimationData Animation, float Start, float End);

internal sealed class AnimationData
{
    public required int Frames { get; init; }
    public required int FramesPerSequence { get; init; }
    public required float Duration { get; init; }
    public required (ushort Bone, byte Track)[] Tracks { get; init; }
    public required Channel[][][] Sequences { get; init; } // [sekwencja][ścieżka][kanał]

    public Vector4 Evaluate(int track, int frame)
    {
        var sequence = Math.Min(frame / Math.Max(1, FramesPerSequence), Sequences.Length - 1);
        var local = frame - sequence * FramesPerSequence;

        Span<float> values = stackalloc float[4];
        var count = 0;
        var missing = -1;
        foreach (var channel in Sequences[sequence][track])
        {
            if (channel.MissingQuaternionPart >= 0)
            {
                missing = channel.MissingQuaternionPart;
                continue;
            }
            foreach (var component in channel.Components)
                if (count < 4) values[count++] = component.At(local);
        }

        if (missing >= 0)
        {
            // Czwarta składowa kwaternionu nie jest zapisana; wynika z długości pozostałych.
            var rest = 1 - values[0] * values[0] - values[1] * values[1] - values[2] * values[2];
            for (var i = 3; i > missing; i--) values[i] = values[i - 1];
            values[missing] = MathF.Sqrt(Math.Max(0, rest));
        }
        return new Vector4(values[0], values[1], values[2], values[3]);
    }
}

/// <summary>Jedna składowa: stała (1 wartość) albo wartość na klatkę, opcjonalnie przez tablicę indeksów.</summary>
internal readonly record struct Component(float[] Values, uint[]? Indices = null)
{
    public float At(int frame)
    {
        if (Values.Length == 0) return 0;
        return Indices is { Length: > 0 }
            ? Values[Math.Min((int)Indices[frame % Indices.Length], Values.Length - 1)]
            : Values[frame % Values.Length];
    }
}

internal sealed record Channel(Component[] Components, int MissingQuaternionPart = -1)
{
    public static Channel Constant(params float[] values) => new(values.Select(v => new Component([v])).ToArray());

    public static Channel Track(float[] values, uint[]? indices = null) => new([new Component(values, indices)]);

    public static Channel Quaternion(float x, float y, float z) =>
        Constant(x, y, z, MathF.Sqrt(Math.Max(0, 1 - x * x - y * y - z * z)));
}
