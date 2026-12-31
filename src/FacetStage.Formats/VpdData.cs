using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>A VPD pose. The numbers have six digits behind the point in the file.</summary>
/// <param name="ModelFile">Of the model it was made with, such as "miku.osm".</param>
public sealed record VpdData(string ModelFile, ImmutableArray<VpdBone> Bones, ImmutableArray<VpdMorph> Morphs);

public sealed record VpdBone(string Name, Vector3 Move, Quaternion Turn);

public sealed record VpdMorph(string Name, float Weight);
