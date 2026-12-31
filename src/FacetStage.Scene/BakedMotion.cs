using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Scene;

/// <summary>What a key of a bone says, without anything around it.</summary>
public readonly record struct BakedPose(Vector3 Move, Quaternion Turn);

/// <summary>What the keys of one bone are to say, for physics to be needed no more.</summary>
/// <param name="Bone">Position in <see cref="Formats.PmmModel.BoneNames"/>.</param>
/// <param name="Poses">One for each frame, from 0 to the last.</param>
/// <param name="Places">Where the film showed the bone in each of these frames, only to see whether the keys bring it there. Empty for a bone that physics does not move.</param>
public sealed record BakedTrack(int Bone, ImmutableArray<BakedPose> Poses, ImmutableArray<Vector3> Places);

/// <summary>The swing of one model as keys.</summary>
/// <param name="Model">Position in <see cref="Formats.PmmDocument.Models"/>.</param>
/// <param name="Bones">In the order of their positions.</param>
/// <param name="IkOff">Positions in <see cref="Formats.PmmModel.IkBones"/>: the IKs that would change these poses, so they have to be off with them.</param>
public sealed record BakedModel(int Model, ImmutableArray<BakedTrack> Bones, ImmutableArray<int> IkOff);
