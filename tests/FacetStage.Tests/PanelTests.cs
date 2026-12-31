using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>What the panels for bones, expressions, curves and models do to the project. The window with them stands in the other part.</summary>
[Collection(GpuCollection.Name)]
public sealed partial class PanelTests
{
    private const int Middle = 0, Left = 1, Right = 2, Alone = 3;

    /// <summary>A middle bone, a pair, and one of the left that has no other.</summary>
    private static PmmDocument Pair() => WithModel(Small(), 1, m => m with { Data = null, BoneNames = ["センター", "左腕", "右腕", "左飾り"] });

    private static PmmBoneNow NowOf(PmmDocument document, int bone) => document.Models[1].Now.Bones[bone];

    private static PmmDocument Posed(params (int Bone, Vector3 Move, Quaternion Turn)[] bones) =>
        bones.Aggregate(Pair(), (document, b) => PoseEdits.SetBone(document, 1, b.Bone, b.Move, b.Turn));

    private static readonly Quaternion Slanted = Quaternion.Normalize(new Quaternion(0.1f, 0.2f, 0.3f, 0.9f)), Other = Quaternion.Normalize(new Quaternion(-0.4f, 0.1f, 0, 0.8f));

    [Fact]
    public void Mirror_LeftAndRight()
    {
        var before = Posed((Left, new Vector3(1, 2, 3), Slanted), (Right, new Vector3(4, 5, 6), Other), (Alone, new Vector3(7, 8, 9), Other));

        var after = PoseEdits.Mirror(before, 1, [Left, Alone]);

        Assert.Equal((new Vector3(-1, 2, 3), true, true), (NowOf(after, Right).Move, NowOf(after, Right).IsEdited, NowOf(after, Right).IsSelected));
        Assert.Equal(new Quaternion(Slanted.X, -Slanted.Y, -Slanted.Z, Slanted.W), NowOf(after, Right).Turn);

        // Where it came from it stays; there it is chosen no more, and the one without another side goes nowhere.
        Assert.Equal((new Vector3(1, 2, 3), Slanted, false), (NowOf(after, Left).Move, NowOf(after, Left).Turn, NowOf(after, Left).IsSelected));
        Assert.Equal(new Vector3(7, 8, 9), NowOf(after, Alone).Move);
        Assert.Equal(Right, after.Models[1].Panel.SelectedBone);

        // Both sides are exchanged.
        after = PoseEdits.Mirror(before, 1, [Left, Right]);
        Assert.Equal((new Vector3(-4, 5, 6), new Vector3(-1, 2, 3)), (NowOf(after, Left).Move, NowOf(after, Right).Move));
        Assert.True(before.Models[1].Bones == after.Models[1].Bones);
        IsWhole(after);
    }

    [Fact]
    public void Mirror_CentreBone()
    {
        var after = PoseEdits.Mirror(Posed((Middle, new Vector3(1, 2, 3), Slanted)), 1, [Middle]);

        Assert.Equal((new Vector3(-1, 2, 3), new Quaternion(Slanted.X, -Slanted.Y, -Slanted.Z, Slanted.W)), (NowOf(after, Middle).Move, NowOf(after, Middle).Turn));
    }

    [Fact]
    public void MirrorTwice_IsTheSame()
    {
        var before = Posed((Left, new Vector3(1, 2, 3), Slanted), (Right, new Vector3(4, 5, 6), Other), (Middle, new Vector3(7, 8, 9), Slanted));

        var after = PoseEdits.Mirror(PoseEdits.Mirror(before, 1, [Middle, Left, Right]), 1, [Middle, Left, Right]);

        Assert.Equal(before.Models[1].Now.Bones.Select(b => (b.Move, b.Turn)), after.Models[1].Now.Bones.Select(b => (b.Move, b.Turn)));
    }

    /// <summary>As they were when they were copied, on any frame, and also on another model that has these names.</summary>
    [Fact]
    public void Copy_IsPastedElsewhere()
    {
        var before = Posed((Left, new Vector3(1, 2, 3), Slanted));
        var copy = PoseCopy.Of(before, 1, [Left, Alone]);
        before = WithModel(new NowValues(before).At(3), 0, m => m with { BoneNames = ["左腕", "頭", "足ＩＫ", "髪"] });

        var after = copy.Paste(before, 1, isMirrored: false);
        Assert.Equal((new Vector3(1, 2, 3), Slanted, true), (NowOf(after, Left).Move, NowOf(after, Left).Turn, NowOf(after, Left).IsEdited));
        Assert.Equal([Left, Alone], after.Models[1].Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => b.Index));

        after = copy.Paste(before, 0, isMirrored: false);
        Assert.Equal(new Vector3(1, 2, 3), after.Models[0].Now.Bones[0].Move);
        Assert.Same(before.Models[1], after.Models[1]);
    }

    [Fact]
    public void Reset_PutsBonesBack()
    {
        var before = Posed((Left, new Vector3(1, 2, 3), Slanted), (Middle, new Vector3(1, 0, 0), Slanted));

        var after = PoseEdits.Reset(before, 1, [Left]);

        Assert.Equal((Vector3.Zero, Quaternion.Identity, true), (NowOf(after, Left).Move, NowOf(after, Left).Turn, NowOf(after, Left).IsEdited));
        Assert.Equal(NowOf(before, Middle), NowOf(after, Middle));
        Assert.Same(after, PoseEdits.Reset(after, 1, [Left]));
    }

    /// <summary>What was changed without a key is chosen, and nothing else; and all that the user could choose in the picture.</summary>
    [Fact]
    public void Select_UnregisteredAndAll()
    {
        var before = Posed((Left, new Vector3(1, 2, 3), Slanted), (Alone, default, Slanted));

        Assert.Equal([Left, Alone], Chosen(KeySelection.Unregistered(before, 1)));
        Assert.Equal([0, 1, 2, 3], Chosen(KeySelection.AllBones(before, 1)));
        var real = Small();
        real.Models[1].Data!.Bones[1].Flags |= BoneFlags.Visible | BoneFlags.Operable;
        try
        {
            Assert.Equal([1], Chosen(KeySelection.AllBones(real, 1)));
        }
        finally
        {
            real.Models[1].Data!.Bones[1].Flags &= ~(BoneFlags.Visible | BoneFlags.Operable);
        }

        static IEnumerable<int> Chosen(PmmDocument document) => document.Models[1].Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => b.Index);
    }

    /// <summary>The order and the signs are those of MMD: pose_numbers, where 20, 30 and 40 were typed one after the other, and what its window for outer parents showed beside.</summary>
    [Theory]
    [InlineData("pose_numbers", "after", "センター", 20, 30, 40)]
    [InlineData("parent_none", "after", "左足ＩＫ", 26.440264f, -31.498762f, 4.538972f)]
    [InlineData("parent_none", "after", "右足ＩＫ", 15.853951f, -26.481796f, 3.233326f)]
    [InlineData("parent_keep", "after_2", "センター", 14.308765f, -45.87077f, -2.856865f)]
    public void Numbers_AreThoseOfMmd(string name, string file, string bone, float x, float y, float z)
    {
        var (_, now) = EditRuleTests.NowOf(EditRecordings.Get(name).Project(file), bone);

        Assert.InRange((BoneAngles.Of(now.Turn) - new Vector3(x, y, z)).Length(), 0, 0.001f);
        Assert.InRange((BoneAngles.Turn(new Vector3(x, y, z)) - now.Turn).Length(), 0, 1e-5f);
    }

    /// <summary>Shown with the digits of the box and typed again, the bone stands as before; at 90 degrees too, where two of the angles turn about the same axis.</summary>
    [Fact]
    public void Numbers_RoundTrip()
    {
        float[] steps = [-180, -135, -90.001f, -90, -89.999f, -89.9f, -45, -0.001f, 0, 12.345f, 45, 89.9f, 89.999f, 90, 90.001f, 120, 179.999f, 180];
        foreach (var x in steps)
        {
            foreach (var y in steps)
            {
                foreach (var z in steps)
                {
                    var turn = BoneAngles.Turn(new Vector3(x, y, z));
                    var shown = Shown(BoneAngles.Of(turn));
                    Assert.True(shown.X is >= -90 and <= 90, $"{x} {y} {z}: {shown}");
                    var again = BoneAngles.Turn(shown);
                    Assert.True(Math.Min((again - turn).Length(), (again + turn).Length()) < 0.001f, $"{x} {y} {z}: {shown}");
                    if (MathF.Abs(x) <= 45 && MathF.Abs(y) < 180 && MathF.Abs(z) < 180)
                    {
                        Assert.True((shown - new Vector3(x, y, z)).Length() < 0.001f, $"{x} {y} {z}: {shown}");
                    }
                }
            }
        }

        Assert.Equal(new Vector3(90, 30, 0), Shown(BoneAngles.Of(BoneAngles.Turn(new Vector3(90, 30, 0)))));
        Assert.Equal(Vector3.Zero, BoneAngles.Of(default));

        static Vector3 Shown(Vector3 angles) => new(MathF.Round(angles.X, 3), MathF.Round(angles.Y, 3), MathF.Round(angles.Z, 3));
    }

    /// <summary>What the panel for the model switches: of the values of now, and of the model for all frames.</summary>
    [Fact]
    public void Model_Switches()
    {
        var before = Small();

        var after = ModelEdits.SetIk(ModelEdits.Show(before, 1, false), 1, 0, false);
        Assert.Equal((false, false), (after.Models[1].IsVisible, after.Models[1].Now.Ik[0]));
        Assert.True(before.Models[1].Display == after.Models[1].Display);
        after = ModelEdits.SetSelfShadow(ModelEdits.SetAdditive(after, 1, true), 1, !before.Models[1].HasSelfShadow);
        Assert.Equal((true, !before.Models[1].HasSelfShadow), (after.Models[1].IsAdditive, after.Models[1].HasSelfShadow));
        Assert.Same(after, ModelEdits.SetIk(ModelEdits.Show(after, 1, false), 1, 0, false));
        Assert.Same(after, ModelEdits.SetAdditive(after, 1, true));
        Assert.Same(before.Models[0], after.Models[0]);
        IsWhole(after);
    }

    /// <summary>In the order of the file: まゆ, 目, リップ, その他.</summary>
    [Fact]
    public void Morphs_OfEachPart()
    {
        var model = Small().Models[1];

        Assert.Equal(["怒り", "", "笑い", ""], Enumerable.Range(0, 4).Select(part => string.Join(",", MorphEdits.OfPart(model, part).Select(i => model.MorphNames[i].Text))));
        Assert.Empty(MorphEdits.OfPart(model with { Data = null }, 0));
    }

    /// <summary>A hidden bone and one that stays where it is are chosen with one that can be dragged: the handles belong to that one.</summary>
    [Fact]
    public void Handles_StandAtABoneThatCanBeDragged()
    {
        ModelData data = new()
        {
            Name = "a",
            Bones =
            [
                new Bone { Name = "隠れた", Flags = BoneFlags.Movable | BoneFlags.Rotatable }, new Bone { Name = "回るだけ", Flags = Seen | BoneFlags.Rotatable },
                new Bone { Name = "動く", Flags = Seen | BoneFlags.Movable | BoneFlags.Rotatable }, new Bone { Name = "髪", Flags = Seen | BoneFlags.Movable },
            ],
        };
        var document = WithModel(Small(), 1, m => m with { Data = data, BoneNames = [.. data.Bones.Select(b => (Cp932Text)b.Name)] });

        Assert.Equal((2, 1), Middles(0, 1, 2));
        Assert.Equal((2, 1), Middles(1, 2, 0));
        Assert.Equal((3, 2), Middles(3, 2));
        Assert.Equal((null, 1), Middles(1, 0));

        (int?, int?) Middles(params int[] bones)
        {
            var model = KeySelection.Bones(document, 1, bones, SelectMode.Only).Models[1];
            return (BoneDrags.Middle(model, moves: true), BoneDrags.Middle(model, moves: false));
        }
    }

    private const BoneFlags Seen = BoneFlags.Visible | BoneFlags.Operable;
}
