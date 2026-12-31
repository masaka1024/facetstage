using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>Makes a copied key into one for another project: what it says of other bones has to mean the same there, or nothing.</summary>
/// <param name="source">From where it was copied.</param>
internal sealed class Fitting(PmmDocument source, PmmDocument document, PasteKind kind)
{
    private readonly Dictionary<PmmBoneRef, PmmBoneRef> _meant = [];
    private readonly HashSet<TrackRef> _loose = [];
    private (Dictionary<int, int> Bones, bool IsSame)? _own;

    /// <summary>The copied tracks with a key that followed a bone and now follows nothing.</summary>
    public IEnumerable<TrackRef> Loose => _loose.Order(Comparer<TrackRef>.Create((a, b) => (a.Kind, a.Owner).CompareTo((b.Kind, b.Owner))));

    /// <param name="track">Its place in the source.</param>
    public PmmKey Fitted(PmmKey key, TrackRef track)
    {
        switch (key)
        {
            case PmmBoneKey bone when kind == PasteKind.Mirrored:
                var (move, turn) = PoseCopy.Mirrored(bone.Move, bone.Turn);
                return bone with { Move = move, Turn = turn };
            case PmmCameraKey camera:
                return camera with { Follow = Meant(camera.Follow, track) };
            case PmmAccessoryKey accessory:
                return accessory with { Parent = Meant(accessory.Parent, track) };
            case PmmDisplayKey display:
                return Fitted(display, track);
            default:
                return key;
        }
    }

    /// <summary>Each IK and each parent for the bone that it belongs to. ASSUMED: for a bone that the other model does not have the IK is on, as in a new model, and it hangs on nothing.</summary>
    private PmmDisplayKey Fitted(PmmDisplayKey key, TrackRef track)
    {
        var (from, to) = (source.Models[source.View.SelectedModel], document.Models[document.View.SelectedModel]);
        var (bones, isSame) = _own ??= Own(from, to);
        ImmutableArray<PmmBoneRef> parents = [.. key.Parents.Select(parent => Meant(parent, track) is var its && its.IsBone && its.Model == to.Number ? Loosened(track) : its)];
        if (isSame && from.IkBones.AsSpan().SequenceEqual(to.IkBones.AsSpan()) && from.ParentableBones.AsSpan().SequenceEqual(to.ParentableBones.AsSpan()))
        {
            return parents.AsSpan().SequenceEqual(key.Parents.AsSpan()) ? key : key with { Parents = parents };
        }

        var (ik, hangs) = (Placed(from.IkBones, key.Ik), Placed(from.ParentableBones, parents));
        if (hangs.Any(p => p.Value.IsBone && !to.ParentableBones.Contains(p.Key)) || hangs.Values.Count(p => p.IsBone) < parents.Count(p => p.IsBone))
        {
            _loose.Add(track);
        }

        return key with
        {
            Ik = [.. to.IkBones.Select(bone => !ik.TryGetValue(bone, out var isOn) || isOn)],
            Parents = [.. to.ParentableBones.Select(bone => hangs.TryGetValue(bone, out var parent) ? parent : PmmBoneRef.None)],
        };

        Dictionary<int, T> Placed<T>(ImmutableArray<int> its, IEnumerable<T> values)
        {
            var placed = new Dictionary<int, T>();
            foreach (var (bone, value) in its.Zip(values))
            {
                // -1 is the whole model.
                if (bone < 0 || bones.ContainsKey(bone))
                {
                    placed.TryAdd(bone < 0 ? bone : bones[bone], value);
                }
            }

            return placed;
        }
    }

    /// <summary>For each bone of one model that the other has too, where it is there.</summary>
    private static (Dictionary<int, int>, bool) Own(PmmModel from, PmmModel to)
    {
        var (names, own, isSame) = (ItemNames.OfBones(from), ItemNames.OfBones(to), ItemNames.AreOfOneFile(from, to));
        return (Enumerable.Range(0, from.BoneNames.Length).Select(i => (Bone: i, To: own.Find(names, i, false, isSame))).Where(p => p.To is not null).ToDictionary(p => p.Bone, p => p.To!.Value), isSame);
    }

    private PmmBoneRef Meant(PmmBoneRef bone, TrackRef track)
    {
        if (!bone.IsBone)
        {
            return bone;
        }

        if (!_meant.TryGetValue(bone, out var its))
        {
            _meant.Add(bone, its = Find(bone));
        }

        return its.IsBone ? its : Loosened(track);
    }

    private PmmBoneRef Loosened(TrackRef track)
    {
        _loose.Add(track);
        return PmmBoneRef.None;
    }

    /// <summary>Another project can have another model with this number, or the same one with other bones.</summary>
    private PmmBoneRef Find(PmmBoneRef bone)
    {
        if (source.FindModel(bone.Model) is not { } old || document.FindModel(bone.Model) is not { } now)
        {
            return PmmBoneRef.None;
        }

        var isSame = ItemNames.AreOfOneFile(old, now);
        if (!isSame && !HaveOneName(old, now))
        {
            return PmmBoneRef.None;
        }

        // Less than 0 is the whole model.
        return bone.Bone < 0 ? bone : bone.Bone < old.BoneNames.Length && ItemNames.OfBones(now).Find(ItemNames.OfBones(old), bone.Bone, false, isSame) is { } place ? bone with { Bone = place } : PmmBoneRef.None;
    }

    /// <summary>As with <see cref="ItemNames"/>: the names of the model files where both are there, else those of the project, if they say enough.</summary>
    private static bool HaveOneName(PmmModel a, PmmModel b)
    {
        var (isReal, name, other) = a.Data is { } x && b.Data is { } y ? (true, x.Name, y.Name) : (false, a.Name.Text, b.Name.Text);
        return name == other && !string.IsNullOrWhiteSpace(name) && (isReal || !name.Contains(ItemNames.Lost));
    }
}
