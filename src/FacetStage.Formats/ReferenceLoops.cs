namespace FacetStage.Formats;

/// <summary>
/// Breaks loops among bone parents, append parents and group (or flip) morphs, so that later stages can
/// follow them to an end. Indices must already be in range. No recursion: chains can be very long.
/// </summary>
internal static class ReferenceLoops
{
    /// <returns>How many links were followed.</returns>
    public static int Break(ModelData model)
    {
        var steps = 0;
        var bones = model.Bones;
        var broken = Chains(bones.Length, i => bones[i].Parent, i => bones[i].Parent = -1, ref steps)
            + Chains(bones.Length, i => bones[i].AppendParent, i => bones[i].AppendParent = -1, ref steps)
            + Groups(model.Morphs, ref steps);

        if (broken > 0)
        {
            model.Warnings.Add($"ボーンの親・付与親・グループモーフの循環参照を {broken} か所で切りました。");
        }

        return steps;
    }

    /// <summary>Each item links to at most one other; cuts the link that returns to the path being walked.</summary>
    private static int Chains(int count, Func<int, int> next, Action<int> cut, ref int steps)
    {
        var broken = 0;
        var visited = new int[count]; // 0 not yet, otherwise 1 + the start of the walk that reached it
        for (var start = 0; start < count; start++)
        {
            var previous = -1;
            var at = start;
            while (at >= 0 && visited[at] == 0)
            {
                steps++;
                visited[at] = start + 1;
                previous = at;
                at = next(at);
            }

            if (at >= 0 && visited[at] == start + 1)
            {
                cut(previous);
                broken++;
            }
        }

        return broken;
    }

    /// <summary>Depth-first walk that drops every offset pointing back at a morph on the current path.</summary>
    private static int Groups(Morph[] morphs, ref int steps)
    {
        const byte OnPath = 1, Done = 2;
        var broken = 0;
        var state = new byte[morphs.Length];
        var path = new Stack<(int Morph, int Next, List<GroupOffset> Kept)>();

        void Enter(int morph)
        {
            state[morph] = OnPath;
            path.Push((morph, 0, []));
        }

        for (var start = 0; start < morphs.Length; start++)
        {
            if (state[start] != 0)
            {
                continue;
            }

            Enter(start);
            while (path.Count > 0)
            {
                steps++;
                var (morph, next, kept) = path.Pop();
                var offsets = morphs[morph].Groups;
                if (next == offsets.Length)
                {
                    state[morph] = Done;
                    morphs[morph].Groups = [.. kept];
                    continue;
                }

                path.Push((morph, next + 1, kept));
                var child = offsets[next].Morph;
                if (state[child] == OnPath)
                {
                    broken++;
                    continue;
                }

                kept.Add(offsets[next]);
                if (state[child] == 0)
                {
                    Enter(child);
                }
            }
        }

        return broken;
    }
}
