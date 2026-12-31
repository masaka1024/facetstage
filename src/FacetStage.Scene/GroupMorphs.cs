using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// The weight each morph acts with: its own plus what the group and flip morphs above it pass down. Every morph is visited once, and a
/// reference that closes a loop is left out.
/// </summary>
internal sealed class GroupMorphs
{
    /// <summary>
    /// In the order in which they are followed: a group has all its weight before it passes some on. A member that must not get anything
    /// is -1; it keeps its place, as a flip morph counts them.
    /// </summary>
    private readonly (int Group, bool IsFlip, GroupOffset[] Members)[] _groups;

    public GroupMorphs(Morph[] morphs)
    {
        // Depth-first post-order: reversed, every group comes before its members except along loops.
        var order = new List<int>(morphs.Length);
        var seen = new bool[morphs.Length];
        var path = new Stack<(int Morph, int Next)>();
        for (var start = 0; start < morphs.Length; start++)
        {
            if (seen[start])
            {
                continue;
            }

            seen[start] = true;
            path.Push((start, 0));
            while (path.TryPop(out var step))
            {
                var members = Members(morphs[step.Morph]);
                if (step.Next == members.Length)
                {
                    order.Add(step.Morph);
                    continue;
                }

                path.Push((step.Morph, step.Next + 1));
                var child = members[step.Next].Morph;
                if ((uint)child < (uint)morphs.Length && !seen[child])
                {
                    seen[child] = true;
                    path.Push((child, 0));
                }
            }
        }

        order.Reverse();
        var rank = new int[morphs.Length];
        for (var i = 0; i < order.Count; i++)
        {
            rank[order[i]] = i;
        }

        _groups = [.. order.Where(group => Members(morphs[group]).Length > 0).Select(group => (
            group, morphs[group].Type == MorphType.Flip,
            Members(morphs[group]).Select(m => (uint)m.Morph < (uint)morphs.Length && rank[m.Morph] > rank[group] ? m : m with { Morph = -1 }).ToArray()))];

        static GroupOffset[] Members(Morph morph) => morph.Type is MorphType.Group or MorphType.Flip ? morph.Groups : [];
    }

    /// <param name="sliders">For each morph. What is not a number counts as 0.</param>
    /// <param name="weights">Receives the result.</param>
    public void Apply(ReadOnlySpan<float> sliders, Span<float> weights)
    {
        for (var i = 0; i < sliders.Length; i++)
        {
            weights[i] = float.IsFinite(sliders[i]) ? sliders[i] : 0;
        }

        foreach (var (group, isFlip, members) in _groups)
        {
            var weight = weights[group];
            if (weight == 0)
            {
                continue;
            }

            if (!isFlip)
            {
                foreach (var (member, rate) in members)
                {
                    Add(weights, member, weight * rate);
                }
            }
            else if (MmdAssumptions.FlipChoice(weight, members.Length) is >= 0 and var choice)
            {
                Add(weights, members[choice].Morph, members[choice].Rate);
            }
        }

        static void Add(Span<float> weights, int member, float more)
        {
            if (member >= 0 && weights[member] + more is var sum && float.IsFinite(sum))
            {
                weights[member] = sum;
            }
        }
    }
}
