using FacetStage.Formats;
using static FacetStage.Tests.PmxBuilder;

namespace FacetStage.Tests;

/// <summary>Loops of references would hang or overflow the later stages, so the readers break them.</summary>
public sealed class ReferenceLoopTests
{
    private const ushort Append = 0x0100;

    private static void Bone(PmxBuilder b, int parent, int append = -1) => b.Bones.Add((b, w) =>
    {
        b.Text(w, "b");
        b.Text(w, "");
        Floats(w, 0, 0, 0);
        b.Index(w, parent);
        w.Write(0);
        w.Write((ushort)(1 | (append >= 0 ? Append : 0)));
        b.Index(w, -1);
        if (append >= 0)
        {
            b.Index(w, append);
            w.Write(1f);
        }
    });

    private static void Group(PmxBuilder b, params int[] morphs) => b.Morphs.Add((b, w) =>
    {
        b.Text(w, "m");
        b.Text(w, "");
        w.Write((byte)4);
        w.Write((byte)0);
        w.Write(morphs.Length);
        foreach (var morph in morphs)
        {
            b.Index(w, morph);
            w.Write(1f);
        }
    });

    private static ModelData Read(PmxBuilder b)
    {
        return PmxReader.Read(new MemoryStream(b.Build()));
    }

    /// <summary>Follows the links from every item and fails if one never ends.</summary>
    private static void AssertNoLoop(int[] next)
    {
        for (var i = 0; i < next.Length; i++)
        {
            var steps = 0;
            for (var at = i; at >= 0; at = next[at])
            {
                Assert.True(steps++ <= next.Length, $"loop through {i}");
            }
        }
    }

    [Fact]
    public void BoneParentsAndAppendParents()
    {
        var b = new PmxBuilder();
        Bone(b, 2);
        Bone(b, 0);
        Bone(b, 1, append: 3);
        Bone(b, 0, append: 2); // reaches the parent loop, and closes an append loop with bone 2

        var model = Read(b);

        AssertNoLoop([.. model.Bones.Select(x => x.Parent)]);
        AssertNoLoop([.. model.Bones.Select(x => x.AppendParent)]);
        Assert.Equal(1, model.Bones.Count(x => x.Parent < 0));
        Assert.Equal(1, model.Bones.Count(x => x.AppendParent >= 0));
        Assert.Contains("循環", Assert.Single(model.Warnings));
    }

    [Fact]
    public void GroupMorphs()
    {
        var b = new PmxBuilder();
        Group(b, 1, 3);
        Group(b, 2);
        Group(b, 0, 2, 3); // back to 0, and to itself
        Group(b);

        var model = Read(b);

        Assert.Equal([1, 3], model.Morphs[0].Groups.Select(o => o.Morph));
        Assert.Equal([2], model.Morphs[1].Groups.Select(o => o.Morph));
        Assert.Equal([3], model.Morphs[2].Groups.Select(o => o.Morph));
        Assert.Contains("循環", Assert.Single(model.Warnings));
    }

    [Fact]
    public void LongChains_AreQuick()
    {
        const int Count = 20_000;
        var b = new PmxBuilder(otherSize: 2);
        for (var i = 0; i < Count; i++)
        {
            Bone(b, (i + 1) % Count);
            Group(b, (i + 1) % Count);
        }

        var model = Read(b);

        Assert.Equal(1, model.Bones.Count(x => x.Parent < 0));
        Assert.Equal(Count - 1, model.Morphs.Sum(m => m.Groups.Length));

        // Once more with all loops whole. Counted and not timed, as the time says more about what else the PC does: each link is followed a few times at most, while a walk that
        // begins anew at each item would follow 200 million.
        for (var i = 0; i < Count; i++)
        {
            model.Bones[i].Parent = model.Bones[i].AppendParent = (i + 1) % Count;
            model.Morphs[i].Groups = [new GroupOffset((i + 1) % Count, 1)];
        }

        Assert.InRange(ReferenceLoops.Break(model), 3 * Count, 5 * Count);
        Assert.Equal(1, model.Bones.Count(x => x.Parent < 0));
    }
}
