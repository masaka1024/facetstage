using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>The keys of the bones that physics moves, and all keys of one kind of expression, where the recordings of MMD do not reach. Those are compared in <see cref="PanelTests"/>.</summary>
public sealed class PhysicsKeyTests
{
    private static readonly TrackRef Smile = new(TrackKind.Morph, 1, 0), Angry = new(TrackKind.Morph, 1, 1), Display = new(TrackKind.Display, 1, 0);

    /// <summary>The hair has keys at 0, 10 with 物理オフ, and 20.</summary>
    private static PmmDocument WithHair() => WithModel(Small(), 1, m => m with
    {
        Bones = m.Bones.SetItem(Hair.Item, [m.Bones[Hair.Item][0], m.Bones[Hair.Item][0] with { Frame = 10, IsPhysicsOff = true, Place = 900 }, m.Bones[Hair.Item][0] with { Frame = 20, Place = 901 }]),
    });

    [Fact]
    public void SelectKeys_LeavesOutThoseWithoutPhysics()
    {
        var before = WithHair().Select(Head, 10).Select(Angry, 10).Select(Display, 15).Select(Hair, 10);

        var after = PhysicsKeys.SelectKeys(before, 1);

        Assert.Equal([0, 20], after.SelectedFrames(Hair));
        Assert.All([Head, Angry, Display], track => Assert.Empty(after.SelectedFrames(track)));
        Assert.Same(before.Models[1].Now, after.Models[1].Now);
        Assert.Same(before.Models[0], after.Models[0]);
        Assert.Same(after, PhysicsKeys.SelectKeys(after, 1));
        IsWhole(after);
    }

    /// <summary>Only the selected keys of these bones change; of the other bones not even the mark.</summary>
    [Fact]
    public void Convert_MeansTheSelectedKeysOfPhysics()
    {
        var before = WithHair().Select(Head, 10).Select(Hair, 0, 10);
        before = PoseEdits.SetBone(before, 1, Head.Item, new(1, 2, 3), Turn(1));
        Assert.True(PhysicsKeys.HasSelected(before, 1));

        var off = PhysicsKeys.Convert(before, 1, isOff: true);
        Assert.Equal([true, true, false], off.Models[1].Bones[Hair.Item].Select(k => k.IsPhysicsOff));
        Assert.Equal(before.Models[1].Bones[Head.Item], off.Models[1].Bones[Head.Item]);
        Assert.Equal([0, 10], off.SelectedFrames(Hair));
        Assert.Equal((false, true), (off.Models[1].Now.Bones[Hair.Item].IsEdited, off.Models[1].Now.Bones[Hair.Item].IsPhysicsOff));
        Assert.True(off.Models[1].Now.Bones[Head.Item].IsEdited);
        Assert.NotEqual(before.Models[1].Now.Bones[Head.Item].Move, off.Models[1].Now.Bones[Head.Item].Move);
        Assert.Same(off, PhysicsKeys.Convert(off, 1, isOff: true));

        var on = PhysicsKeys.Convert(off, 1, isOff: false);
        Assert.All(on.Models[1].Bones[Hair.Item], key => Assert.False(key.IsPhysicsOff));
        Assert.Equal((false, false), (on.Models[1].Now.Bones[Hair.Item].IsEdited, on.Models[1].Now.Bones[Hair.Item].IsPhysicsOff));
        Assert.True(on.Models[1].Now.Bones[Head.Item].IsEdited);
        IsWhole(off);
        IsWhole(on);
    }

    [Fact]
    public void WithoutPhysicsOrTheModelFile_NothingHappens()
    {
        var selected = WithHair().Select(Hair, 0);
        foreach (var data in new[] { null, WithBodies(selected.Models[1].Data!) })
        {
            var before = WithModel(selected, 1, m => m with { Data = data });
            Assert.False(PhysicsKeys.HasSelected(before, 1));
            Assert.Same(before, PhysicsKeys.SelectBones(before, 1));
            Assert.Same(before, PhysicsKeys.SelectKeys(before, 1));
            Assert.Same(before, PhysicsKeys.Convert(before, 1, isOff: true));
        }

        Assert.False(PhysicsKeys.HasSelected(WithHair().Select(Head, 10), 1));
    }

    [Fact]
    public void SelectBones_ShowsTheLast()
    {
        var before = WithModel(Small(), 1, m => m with { Data = WithBodies(m.Data!, [.. m.Data!.RigidBodies, m.Data.RigidBodies[1] with { Bone = 1 }]) }).Select(Head, 10);
        var after = PhysicsKeys.SelectBones(before, 1);
        Assert.Equal([false, true, false, true], after.Models[1].Now.Bones.Select(b => b.IsSelected));
        Assert.Equal(Hair.Item, after.Models[1].Panel.SelectedBone);
        Assert.Equal([10], after.SelectedFrames(Head));
    }

    /// <summary>笑い is one of リップ, 怒り one of まゆ; for 目 there is none.</summary>
    [Fact]
    public void RemoveMorphKeys_OfOneKind()
    {
        var before = Small().Select(Head, 10);

        var after = MorphEdits.RemoveKeys(before, 1, 0);

        Assert.Equal([0], after.Frames(Angry));
        Assert.Equal(0, after.Models[1].Morphs[Angry.Item][0].Weight);
        Assert.Equal(before.Models[1].Morphs[Smile.Item], after.Models[1].Morphs[Smile.Item]);
        Assert.Equal([10], after.SelectedFrames(Head));
        Assert.Same(before.Models[0], after.Models[0]);
        IsWhole(after);

        // There is nothing more to remove, also when what is left is selected.
        var selected = after.Select(Angry, 0);
        Assert.Same(selected, MorphEdits.RemoveKeys(selected, 1, 0));
        Assert.Same(before, MorphEdits.RemoveKeys(before, 1, 1));
        var unknown = WithModel(before, 1, m => m with { Data = null });
        Assert.Same(unknown, MorphEdits.RemoveKeys(unknown, 1, 0));
    }
}
