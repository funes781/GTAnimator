using System.Numerics;

namespace GTAnimator.Core;

/// <summary>A mesh part in the rest pose. Each vertex has 4 bones and 4 weights.</summary>
public sealed record Mesh(Vector3[] Positions, Vector3[] Normals, int[] Bones, float[] Weights, ushort[] Triangles)
{
    /// <summary>Where each vertex lies on the texture; 0..1 from the top left, repeating outside.</summary>
    public Vector2[]? UVs { get; init; }

    public Texture? Texture { get; init; }

    /// <summary>The see-through parts of the texture are holes (hair, grilles).</summary>
    public bool CutOut { get; init; }

    /// <summary>Moves the vertices with the bones. <paramref name="bones"/> are transforms from the rest pose.</summary>
    public void Skin(Matrix4x4[] bones, Vector3[] positions, Vector3[] normals)
    {
        for (var v = 0; v < Positions.Length; v++)
        {
            Vector3 position = default, normal = default;
            var total = 0f;
            for (var i = v * 4; i < v * 4 + 4; i++)
            {
                var weight = Weights[i];
                if (weight <= 0) continue;
                position += Vector3.Transform(Positions[v], bones[Bones[i]]) * weight;
                normal += Vector3.TransformNormal(Normals[v], bones[Bones[i]]) * weight;
                total += weight;
            }
            positions[v] = total > 0 ? position / total : Positions[v];
            normals[v] = total > 0 ? normal / total : Normals[v];
        }
    }
}

public sealed record PedModel(string Name, Skeleton Skeleton, IReadOnlyList<Mesh> Meshes);

/// <summary>A static object of the game, in its own space (Z up).</summary>
public sealed record PropModel(string Name, IReadOnlyList<Mesh> Meshes)
{
    /// <summary>The name or file path it was loaded from.</summary>
    public string Source { get; init; } = Name;

    /// <summary>The smallest box along the prop's own axes that holds it.</summary>
    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var points = Meshes.SelectMany(m => m.Positions);
        return (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
    }

    /// <summary>The meshes made to follow one transform, as a rigid object.</summary>
    public IEnumerable<Mesh> Rigid(int bone) => Meshes.Select(mesh =>
    {
        var bones = new int[mesh.Positions.Length * 4];
        var weights = new float[mesh.Positions.Length * 4];
        for (var v = 0; v < mesh.Positions.Length; v++)
            (bones[v * 4], weights[v * 4]) = (bone, 1);
        return mesh with { Bones = bones, Weights = weights };
    });
}

/// <summary>Where a prop sits on the ped: the bone it follows and its offset in that bone's space.</summary>
public sealed record PropAttachment(ushort BoneTag, Vector3 Position, Quaternion Rotation)
{
    /// <summary>The prop's place in the world, given the transform of its bone.</summary>
    public Matrix4x4 On(Matrix4x4 bone) =>
        Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position) * bone;

    /// <summary>The bone the game hangs props on: the grip point of the hand, or the hand itself; -1 if neither exists.</summary>
    public static int HandBone(Skeleton skeleton, bool right)
    {
        foreach (var tag in right ? new ushort[] { 28422, 57005 } : [60309, 18905])
            for (var i = 0; i < skeleton.Bones.Count; i++)
                if (skeleton.Bones[i].Tag == tag)
                    return i;
        return -1;
    }
}
