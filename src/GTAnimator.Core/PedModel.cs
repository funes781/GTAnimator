using System.Numerics;

namespace GTAnimator.Core;

/// <summary>Fragment siatki w pozie spoczynkowej. Na wierzchołek przypadają 4 kości i 4 wagi.</summary>
public sealed record Mesh(Vector3[] Positions, Vector3[] Normals, int[] Bones, float[] Weights, ushort[] Triangles)
{
    /// <summary>Przesuwa wierzchołki za kośćmi. <paramref name="bones"/> to przekształcenia od pozy spoczynkowej.</summary>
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
