using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// The bones of a model that take something from one that is calculated later, and what they take: how that one was in the frame before
/// (<see cref="MmdAssumptions.FollowsLaterParent"/>, <see cref="MmdAssumptions.AppendsFromLater"/>).
/// </summary>
internal sealed class LaterBones
{
    private readonly (int Bone, int Parent)[] _children;
    private readonly (int Bone, int Source)[] _followers;
    private readonly Matrix4x4[] _skins;
    private readonly Quaternion[] _turns;

    /// <summary>For each bone, its place in <see cref="_followers"/>, or -1; and whether the source is of the same layer.</summary>
    private readonly int[] _places;
    private readonly bool[] _isSameLayer;

    private LaterBones(int count, List<(int Bone, int Parent)> children, List<(int Bone, int Source, bool IsSameLayer)> followers)
    {
        _children = [.. children];
        _followers = [.. followers.Select(f => (f.Bone, f.Source))];
        _skins = new Matrix4x4[_children.Length];
        _turns = new Quaternion[_followers.Length];
        _places = new int[count];
        _isSameLayer = new bool[count];
        Array.Fill(_places, -1);
        foreach (var (place, follower) in followers.Index())
        {
            (_places[follower.Bone], _isSameLayer[follower.Bone]) = (place, follower.IsSameLayer);
        }
    }

    /// <summary>See <see cref="SceneModel.EarlierFrames"/>.</summary>
    public int EarlierFrames { get; private init; }

    /// <summary>The bones that hang on a later one.</summary>
    public IEnumerable<int> Children => _children.Select(c => c.Bone);

    /// <summary>Null when the model has none, as nearly all.</summary>
    /// <param name="steps">In the order of calculation.</param>
    /// <param name="layerOf">What is calculated together, append and IK, for each bone.</param>
    public static LaterBones? Of(ModelData data, BoneStep[] steps, IkChain?[] chains, Func<BoneStep, int> layerOf, ICollection<string> warnings)
    {
        var ranks = new int[steps.Length];
        foreach (var (rank, step) in steps.Index())
        {
            ranks[step.Bone] = rank;
        }

        // The order of a PMD is one of IK and append only. Its parents come in the order of their numbers: the tips of its IK bones stand on
        // the same frame in all recordings.
        bool IsLater(int other, int bone) => data.Format == ModelFormat.Pmd ? other > bone : ranks[other] > ranks[bone];
        var children = steps.Where(s => s.Parent >= 0 && IsLater(s.Parent, s.Bone)).Select(s => (s.Bone, s.Parent)).ToList();
        if (children.Count > 0)
        {
            var inside = InsideIk(steps, chains);
            children.RemoveAll(c => inside[c.Bone]);
        }

        // The movement is that of the same frame, so only a follower that turns is late.
        var followers = steps.Where(s => s.AppendParent >= 0 && ranks[s.AppendParent] > ranks[s.Bone] && (data.Bones[s.Bone].Flags & BoneFlags.AppendRotation) != 0)
            .Select(s => (s.Bone, s.AppendParent, steps[ranks[s.AppendParent]] is var source && source.IsAfterPhysics == s.IsAfterPhysics && layerOf(source) == layerOf(s))).ToList();
        if (children.Count + followers.Count == 0)
        {
            return null;
        }

        var frames = FramesBack(steps, chains, [.. children.Select(c => c.Bone)], [.. followers.Select(f => f.Bone)]);
        if (frames > MmdAssumptions.MostEarlierFrames)
        {
            frames = MmdAssumptions.MostEarlierFrames;
            warnings.Add($"計算の順番が後のボーンに頼るつながりが、長いか輪になっているため、{frames} フレーム前までで打ち切ります。");
        }

        return new LaterBones(steps.Length, children, followers) { EarlierFrames = frames };
    }

    /// <summary>Notes how the later bones are now, for the frame that is solved next.</summary>
    public void Keep(Skeleton skeleton)
    {
        for (var i = 0; i < _children.Length; i++)
        {
            _skins[i] = skeleton.Skin[_children[i].Parent];
        }

        for (var i = 0; i < _followers.Length; i++)
        {
            _turns[i] = skeleton.Turns[_followers[i].Source];
        }
    }

    /// <summary>Lets the children hang where their parents were.</summary>
    public void Hang(Skeleton skeleton)
    {
        for (var i = 0; i < _children.Length; i++)
        {
            skeleton.HangOnEarlier(_children[i].Bone, _skins[i]);
        }
    }

    /// <summary>The turn that a follower takes from the frame before, if its source is later.</summary>
    /// <param name="isAgain">After the IK of its layer, when all sources of the same layer are calculated: then only those of later ones count.</param>
    public bool HasTurn(int follower, bool isAgain, out Quaternion turn)
    {
        var place = _places[follower];
        var isLater = place >= 0 && !(isAgain && _isSameLayer[follower]);
        turn = isLater ? _turns[place] : default;
        return isLater;
    }

    /// <summary>
    /// The bones between the target of an IK and its uppermost link, without that link. IK calculates them one after the other, so they
    /// hang on their parents of the same frame wherever these stand in the file. Undecided, as no recorded model has links in another order.
    /// </summary>
    private static bool[] InsideIk(BoneStep[] steps, IkChain?[] chains)
    {
        var parents = new int[steps.Length];
        foreach (var step in steps)
        {
            parents[step.Bone] = step.Parent;
        }

        var inside = new bool[steps.Length];
        foreach (var chain in chains)
        {
            if (chain is null)
            {
                continue;
            }

            var links = chain.Links.Select(l => l.Bone).ToHashSet();
            var top = -1;
            for (var (at, left) = (chain.Target, links.Count); at >= 0 && left > 0; at = parents[at])
            {
                if (links.Contains(at))
                {
                    top = at;
                    left--;
                }
            }

            for (var at = chain.Target; top >= 0 && at != top; at = parents[at])
            {
                inside[at] = true;
            }
        }

        return inside;
    }

    /// <summary>
    /// How many frames before the current one something is taken from at most, counted no further than one more than is allowed. What a bone needs:
    /// its place needs its turn and the place of its parent, its turn that of the bone it follows, and a link of IK the places of all that
    /// the IK looks at. A later parent or source is needed as it was a frame earlier.
    /// </summary>
    private static int FramesBack(BoneStep[] steps, IkChain?[] chains, HashSet<int> children, HashSet<int> followers)
    {
        const int most = MmdAssumptions.MostEarlierFrames + 1;
        var count = steps.Length;
        var needs = new List<(int What, int Of, int Later)>();    // places, then turns, then IKs
        foreach (var step in steps)
        {
            needs.Add((step.Bone, count + step.Bone, 0));
            if (step.Parent >= 0)
            {
                needs.Add((step.Bone, step.Parent, children.Contains(step.Bone) ? 1 : 0));
            }

            if (step.AppendParent >= 0)
            {
                needs.Add((count + step.Bone, count + step.AppendParent, followers.Contains(step.Bone) ? 1 : 0));
            }

            if (chains[step.Bone] is { } chain)
            {
                var ik = (2 * count) + step.Bone;
                needs.Add((ik, chain.Goal, 0));
                needs.Add((ik, chain.Target, 0));
                foreach (var link in chain.Links)
                {
                    needs.Add((ik, link.Bone, 0));
                    needs.Add((count + link.Bone, ik, 0));
                }
            }
        }

        // Every number only grows, and to no more than the most, so this ends, also in a ring.
        var users = needs.ToLookup(n => n.Of);
        var frames = new int[3 * count];
        var changed = new Queue<int>();
        foreach (var need in needs.Where(n => n.Later > 0))
        {
            Raise(need.What, 1);
        }

        while (changed.TryDequeue(out var of))
        {
            foreach (var need in users[of])
            {
                Raise(need.What, Math.Min(most, frames[of] + need.Later));
            }
        }

        return frames.Max();

        void Raise(int what, int to)
        {
            if (to > frames[what])
            {
                frames[what] = to;
                changed.Enqueue(what);
            }
        }
    }
}
