using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What the graphics card should make of the vertices of a model, calculated here from the solved bones and morphs.</summary>
internal sealed record CpuMesh(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, Vector4[] ExtraUvs)
{
    public static CpuMesh Of(SceneModel model)
    {
        var vertices = model.Data.Vertices;
        Vector3[] morphed = [.. vertices.Select(vertex => vertex.Position)];
        Vector2[] uvs = [.. vertices.Select(vertex => vertex.Uv)];
        Vector4[] extraUvs = [.. vertices.SelectMany(vertex => new[] { vertex.AddUv1, vertex.AddUv2, vertex.AddUv3, vertex.AddUv4 })];
        Morphs.ApplyToVertices(model.Data.Morphs, model.Weights, morphed, uvs, extraUvs);
        var (positions, normals) = (new Vector3[vertices.Length], new Vector3[vertices.Length]);
        new Skinning(model.Data.Bones.Length).Apply(vertices, morphed, model.Skin, positions, normals);
        return new CpuMesh(positions, normals, uvs, extraUvs);
    }
}

internal static class ObjectStateExtensions
{
    /// <summary>Each of them is calculated anew whenever it is asked for.</summary>
    extension(ObjectState state)
    {
        public Vector3[] Positions => CpuMesh.Of(state.Pose).Positions;
        public Vector3[] Normals => CpuMesh.Of(state.Pose).Normals;
        public Vector2[] Uvs => CpuMesh.Of(state.Pose).Uvs;
    }
}
