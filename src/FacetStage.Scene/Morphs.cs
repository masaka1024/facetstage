using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

internal static class Morphs
{
    /// <summary>
    /// Adds bone morphs to the movements of the bones, in the order that <see cref="MmdAssumptions.WithMorph"/> says.
    /// </summary>
    public static void ApplyToBones(Morph[] morphs, ReadOnlySpan<float> weights, Span<Vector3> shifts, Span<Quaternion> turns)
    {
        for (var i = 0; i < morphs.Length; i++)
        {
            var weight = weights[i];
            if (weight == 0 || morphs[i].Type != MorphType.Bone)
            {
                continue;
            }

            foreach (ref readonly var offset in morphs[i].Bones.AsSpan())
            {
                if ((uint)offset.Bone >= (uint)shifts.Length)
                {
                    continue;
                }

                shifts[offset.Bone] += offset.Translation * weight;

                // Four zeros are no rotation, and have no direction to normalize.
                if (!offset.Rotation.IsIdentity && offset.Rotation.LengthSquared() > 0)
                {
                    ref var turn = ref turns[offset.Bone];
                    turn = MmdAssumptions.WithMorph(turn, MmdMath.Part(Quaternion.Normalize(offset.Rotation), weight));
                }
            }
        }
    }

    /// <summary>The way back from <see cref="ApplyToBones"/>, for one bone.</summary>
    public static void TakeFromBone(Morph[] morphs, ReadOnlySpan<float> weights, int bone, ref Vector3 shift, ref Quaternion turn)
    {
        for (var i = morphs.Length - 1; i >= 0; i--)
        {
            var weight = weights[i];
            if (weight == 0 || morphs[i].Type != MorphType.Bone)
            {
                continue;
            }

            for (var j = morphs[i].Bones.Length - 1; j >= 0; j--)
            {
                ref readonly var offset = ref morphs[i].Bones[j];
                if (offset.Bone != bone)
                {
                    continue;
                }

                shift -= offset.Translation * weight;
                if (!offset.Rotation.IsIdentity && offset.Rotation.LengthSquared() > 0)
                {
                    turn = MmdAssumptions.WithoutMorph(turn, MmdMath.Part(Quaternion.Normalize(offset.Rotation), weight));
                }
            }
        }
    }

    /// <summary>
    /// Applies vertex and UV morphs to copies of the model's positions and texture coordinates. Programs leave this to the renderer; it is here as the
    /// answer that tests compare with, as <see cref="Skinning"/>.
    /// </summary>
    /// <param name="extraUvs">Four for each vertex, one after the other.</param>
    public static void ApplyToVertices(Morph[] morphs, ReadOnlySpan<float> weights, Span<Vector3> positions, Span<Vector2> uvs, Span<Vector4> extraUvs)
    {
        for (var i = 0; i < morphs.Length; i++)
        {
            var weight = weights[i];
            if (weight == 0)
            {
                continue;
            }

            foreach (var offset in morphs[i].Vertices)
            {
                positions[offset.Vertex] += offset.Offset * weight;
            }

            foreach (var offset in morphs[i].Uvs)
            {
                if (morphs[i].Type == MorphType.Uv)
                {
                    uvs[offset.Vertex] += new Vector2(offset.Offset.X, offset.Offset.Y) * weight;
                }
                else
                {
                    extraUvs[(offset.Vertex * 4) + (morphs[i].Type - MorphType.Uv1)] += offset.Offset * weight;
                }
            }
        }
    }
}
