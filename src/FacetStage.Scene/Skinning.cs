using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// Deforms vertices on the CPU. Programs only use the two helpers: the renderer has the same formulas in deform.hlsl. <see cref="Apply"/> is the
/// answer that tests compare those with, so each change of a rule has to be made in both.
/// </summary>
public sealed class Skinning(int boneCount)
{
    private readonly Quaternion[] _rotations = new Quaternion[boneCount];

    /// <summary>The dual parts of the bones' dual quaternions; <see cref="_rotations"/> are the real parts.</summary>
    private readonly Quaternion[] _duals = new Quaternion[boneCount];

    /// <param name="vertices">Weights and normals.</param>
    /// <param name="morphed">The positions after vertex morphs.</param>
    /// <param name="bones">For each bone, the rigid matrix that moves a vertex from the rest pose.</param>
    /// <param name="positions">Receives the deformed positions.</param>
    /// <param name="normals">Receives the deformed unit normals; a zero normal stays zero.</param>
    public void Apply(
        ReadOnlySpan<Vertex> vertices, ReadOnlySpan<Vector3> morphed, ReadOnlySpan<Matrix4x4> bones,
        Span<Vector3> positions, Span<Vector3> normals)
    {
        for (var i = 0; i < bones.Length; i++)
        {
            (_rotations[i], _duals[i]) = DualQuaternion(bones[i]);
        }

        for (var i = 0; i < vertices.Length; i++)
        {
            ref readonly var v = ref vertices[i];
            var position = morphed[i];
            var normal = v.Normal;
            if (v.WeightType == WeightType.Sdef && v.Bone0 >= 0 && v.Bone1 >= 0)
            {
                Spherical(v, bones, ref position, ref normal);
            }
            else if (v.WeightType == WeightType.Qdef)
            {
                Dual(v, ref position, ref normal);
            }
            else
            {
                Linear(v, bones, ref position, ref normal);
            }

            positions[i] = position;
            var length = normal.LengthSquared();
            normals[i] = length > 1e-20f ? normal / MathF.Sqrt(length) : Vector3.Zero;
        }
    }

    /// <summary>A rigid matrix as a unit dual quaternion.</summary>
    public static (Quaternion Real, Quaternion Dual) DualQuaternion(in Matrix4x4 bone)
    {
        var rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(bone));
        return (rotation, new Quaternion(bone.Translation, 0) * rotation * 0.5f);
    }

    /// <summary>What each of the two bones of SDEF moves so that the centre follows both.</summary>
    public static (Vector3 Centre0, Vector3 Centre1) SdefCentres(in Vertex v)
    {
        var mean = v.SdefR0 * v.Weight0 + v.SdefR1 * (1 - v.Weight0);
        return (v.SdefC + (v.SdefR0 - mean) * 0.5f, v.SdefC + (v.SdefR1 - mean) * 0.5f);
    }

    /// <summary>BDEF1, 2 and 4: the weighted mean of where each bone takes the vertex.</summary>
    private static void Linear(in Vertex v, ReadOnlySpan<Matrix4x4> bones, ref Vector3 position, ref Vector3 normal)
    {
        var (sumPosition, sumNormal, total) = (Vector3.Zero, Vector3.Zero, 0f);
        for (var slot = 0; slot < 4; slot++)
        {
            var (bone, weight) = Slot(v, slot);
            if (bone >= 0 && weight != 0)
            {
                sumPosition += Vector3.Transform(position, bones[bone]) * weight;
                sumNormal += Vector3.TransformNormal(normal, bones[bone]) * weight;
                total += weight;
            }
        }

        // Dividing by the total keeps a vertex in place when a file's weights do not add up to 1.
        if (MathF.Abs(total) > 1e-6f)
        {
            position = sumPosition / total;
            normal = sumNormal;
        }
        else if (v.Bone0 >= 0)
        {
            position = Vector3.Transform(position, bones[v.Bone0]);
            normal = Vector3.TransformNormal(normal, bones[v.Bone0]);
        }
    }

    /// <summary>
    /// SDEF: the vertex turns around the centre C by the bones' blended rotation, and C is placed by both
    /// bones, using the reference points R0 and R1. With two equal bone matrices this is BDEF2.
    /// </summary>
    private void Spherical(in Vertex v, ReadOnlySpan<Matrix4x4> bones, ref Vector3 position, ref Vector3 normal)
    {
        var (w0, w1) = (v.Weight0, 1 - v.Weight0);
        var (centre0, centre1) = SdefCentres(v);
        var rotation = Quaternion.Slerp(_rotations[v.Bone0], _rotations[v.Bone1], w1);
        position = Vector3.Transform(position - v.SdefC, rotation)
            + Vector3.Transform(centre0, bones[v.Bone0]) * w0
            + Vector3.Transform(centre1, bones[v.Bone1]) * w1;
        normal = Vector3.Transform(normal, rotation);
    }

    /// <summary>QDEF: blends the bones' dual quaternions.</summary>
    private void Dual(in Vertex v, ref Vector3 position, ref Vector3 normal)
    {
        var (real, dual) = (default(Quaternion), default(Quaternion));
        for (var slot = 0; slot < 4; slot++)
        {
            var (bone, weight) = Slot(v, slot);
            if (bone < 0 || weight == 0)
            {
                continue;
            }

            // q and -q are the same rotation; add the one on the same side as what is already there.
            var signed = Quaternion.Dot(real, _rotations[bone]) < 0 ? -weight : weight;
            real += _rotations[bone] * signed;
            dual += _duals[bone] * signed;
        }

        var length = real.Length();
        if (length <= 1e-6f)
        {
            return;
        }

        real *= 1 / length;
        dual *= 1 / length;
        var move = dual * Quaternion.Conjugate(real);
        position = Vector3.Transform(position, real) + 2 * new Vector3(move.X, move.Y, move.Z);
        normal = Vector3.Transform(normal, real);
    }

    private static (int Bone, float Weight) Slot(in Vertex v, int slot) => slot switch
    {
        0 => (v.Bone0, v.Weight0),
        1 => (v.Bone1, v.Weight1),
        2 => (v.Bone2, v.Weight2),
        _ => (v.Bone3, v.Weight3),
    };
}
