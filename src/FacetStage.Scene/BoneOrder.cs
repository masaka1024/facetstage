using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>One bone in the order in which bones are calculated.</summary>
/// <param name="Parent">-1 for none, also when the file's parent does not exist or would close a loop.</param>
/// <param name="AppendParent">The bone whose movement is added, with the same rule.</param>
public readonly record struct BoneStep(int Bone, int Parent, int AppendParent, bool IsAfterPhysics);

/// <summary>
/// MMD's order: what comes after physics last, then by layer, then as the file lists the bones. That the flag counts also without physics is seen in
/// move_rig, bones 物理後付与, 物理後ローカル and 物理後IKの付与, frames 320 to 360.
/// </summary>
public static class BoneOrder
{
    private const BoneFlags Append = BoneFlags.AppendRotation | BoneFlags.AppendTranslation;

    /// <param name="warnings">Is told, for the user, when loops had to be cut.</param>
    public static BoneStep[] Of(ModelData model, ICollection<string>? warnings = null)
    {
        var bones = model.Bones;
        var isPmd = model.Format == ModelFormat.Pmd;

        // A PMD has a list of IKs with an order of its own.
        var places = Enumerable.Range(0, bones.Length).ToArray();
        if (isPmd)
        {
            foreach (var (place, bone) in model.IkOrder.Index())
            {
                if ((uint)bone < (uint)bones.Length)
                {
                    places[bone] = place;
                }
            }
        }

        bool IsAfterPhysics(int bone) => (bones[bone].Flags & BoneFlags.AfterPhysics) != 0;
        var order = Enumerable.Range(0, bones.Length)
            .OrderBy(IsAfterPhysics)
            .ThenBy(i => isPmd ? MmdAssumptions.PmdLayer(bones[i]) : bones[i].Layer)
            .ThenBy(i => places[i])
            .ToArray();
        var ranks = new int[bones.Length];
        foreach (var (rank, bone) in order.Index())
        {
            ranks[bone] = rank;
        }

        var loops = 0;
        var parents = Cut([.. bones.Select(b => b.Parent)], ref loops);
        var sources = Cut([.. bones.Select(b => (b.Flags & Append) != 0 ? b.AppendParent : -1)], ref loops);
        if (loops > 0)
        {
            warnings?.Add($"ボーンの親か付与親が輪になっているため、{loops} か所で切りました。");
        }

        int Allowed(int bone, int other, bool isLaterAllowed) => other >= 0 && ranks[other] > ranks[bone] && !isLaterAllowed ? -1 : other;
        return [.. order.Select(i => new BoneStep(
            i, Allowed(i, parents[i], MmdAssumptions.FollowsLaterParent), Allowed(i, sources[i], MmdAssumptions.AppendsFromLater), IsAfterPhysics(i)))];
    }

    /// <summary>All bones, a parent before its children.</summary>
    /// <param name="parents">Without loops.</param>
    public static int[] ParentsFirst(int[] parents)
    {
        var order = new int[parents.Length];
        var isDone = new bool[parents.Length];
        var count = 0;
        for (var start = 0; start < parents.Length; start++)
        {
            var first = count;
            for (var at = start; at >= 0 && !isDone[at]; at = parents[at])
            {
                isDone[at] = true;
                order[count++] = at;
            }

            Array.Reverse(order, first, count - first);
        }

        return order;
    }

    /// <summary>Each item names at most one other. Names that do not exist and those that return to the way being walked become -1.</summary>
    private static int[] Cut(int[] links, ref int loops)
    {
        var seen = new int[links.Length]; // 0 not yet, otherwise 1 + the start of the walk that came here
        for (var start = 0; start < links.Length; start++)
        {
            var (previous, at) = (-1, start);
            while (at >= 0 && seen[at] == 0)
            {
                seen[at] = start + 1;
                links[at] = (uint)links[at] < (uint)links.Length ? links[at] : -1;
                (previous, at) = (at, links[at]);
            }

            if (previous >= 0 && at >= 0 && seen[at] == start + 1)
            {
                links[previous] = -1;
                loops++;
            }
        }

        return links;
    }
}
