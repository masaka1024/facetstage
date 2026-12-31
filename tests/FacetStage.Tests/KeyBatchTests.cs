using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>Copying keys, selecting ranges of them and changing many at once, where the recordings of MMD do not reach. Those are compared in <see cref="KeyBatchRecordingTests"/>.</summary>
public sealed class KeyBatchTests
{
    private static readonly TrackRef Angry = new(TrackKind.Morph, 1, 1), Smile = new(TrackKind.Morph, 1, 0), Display = new(TrackKind.Display, 1, 0), Camera = new(TrackKind.Camera, 0, 0),
        Light = new(TrackKind.Light, 0, 0), Hat = new(TrackKind.Accessory, 0, 0);

    /// <summary>Without the key at the last frame that there can be, which nothing can pass.</summary>
    private static PmmDocument Free() => WithModel(Small(), 1, m => m with { Bones = m.Bones.SetItem(2, m.Bones[2][..2]) });

    private static PmmDocument At(PmmDocument document, int frame) => new NowValues(document).At(frame);

    private static PmmDocument On(PmmDocument document, int model) => document with { View = document.View with { SelectedModel = model } };

    private static PmmDocument Named(PmmDocument document, int model, params string[] bones) => WithModel(document, model, m => m with { Data = null, BoneNames = [.. bones.Select(b => (Cp932Text)b)] });

    private static PmmBoneKey KeyAt(PmmDocument document, TrackRef track, int frame) => Assert.IsType<PmmBoneKey>(document.Keys(track).Single(k => k.Frame == frame));

    [Fact]
    public void Paste_OtherModel_ByName()
    {
        // The other model has them in another order, and one not at all.
        var before = Named(Small(), 0, "頭", "足ＩＫ", "髪", "別");
        before = WithModel(before, 0, m => m with { IkBones = [1] });
        before = before.Select(Head, 10, 20).Select(Centre, 30).Select(Angry, 30).Select(Display, 15);
        var copy = KeyClipboard.Copy(before);

        var after = copy.Paste(On(before, 0), 100, PasteKind.Same, out var missing);

        Assert.Equal(["センター"], missing);
        TrackRef head = new(TrackKind.Bone, 0, 0), angry = Angry with { Owner = 0 };
        Assert.Equal([0, 100, 110], after.Frames(head));
        Assert.Equal([100, 110], after.SelectedFrames(head));
        Assert.Equal(KeyAt(before, Head, 20).Turn, KeyAt(after, head, 110).Turn);
        Assert.Equal(KeyAt(before, Head, 20).Interpolation, KeyAt(after, head, 110).Interpolation);
        Assert.Equal([0, 120], after.Frames(angry));

        // The IK goes by its name as well, and nothing hangs on itself.
        var key = after.Models[0].Display.Single(k => k.Frame == 105);
        Assert.Equal(before.Models[1].Display[1].Ik, key.Ik);
        Assert.All(key.Parents, p => Assert.True(p.IsNone));
        Assert.Same(before.Models[1], after.Models[1]);
        Assert.Equal(120, after.Models[0].LastFrame);
        IsWhole(after);
    }

    [Fact]
    public void Paste_WhereNothingHasTheName_IsRefused()
    {
        var before = Named(Small().Select(Head, 10), 0, "一", "二", "三", "四");
        Assert.Contains("頭", Assert.Throws<EditException>(() => KeyClipboard.Copy(before).Paste(On(before, 0), 0, PasteKind.Same)).Message);
        Assert.Throws<EditException>(() => KeyClipboard.Copy(Small()).Paste(Small(), 0, PasteKind.Same));
        Assert.True(KeyClipboard.Copy(Small()).IsEmpty);
    }

    /// <summary>As they were when they were copied.</summary>
    [Fact]
    public void Paste_AfterTheSourceChanged()
    {
        var before = Small().Select(Head, 10);
        var copy = KeyClipboard.Copy(before);
        var changed = KeyEdits.Delete(before);
        Assert.Equal([0, 20, 40], changed.Frames(Head));

        var after = copy.Paste(changed, 50, PasteKind.Same);

        Assert.Equal(KeyAt(before, Head, 10) with { Frame = 0, Place = 0 }, KeyAt(after, Head, 50) with { Frame = 0, Place = 0 });
        Assert.Equal(1, copy.Count);
        IsWhole(after);

        // Twice at one place is the same as once.
        Assert.Same(after, copy.Paste(after, 50, PasteKind.Same));
    }

    [Fact]
    public void Paste_ReplacesKeys_AndShowsThem()
    {
        var before = At(Small(), 20).Select(Head, 10, 40).Select(Angry, 10);

        var after = KeyClipboard.Copy(before).Paste(before, 20, PasteKind.Same);

        Assert.Equal([0, 10, 20, 40, 50], after.Frames(Head));
        Assert.Equal([20, 50], after.SelectedFrames(Head));
        Assert.Equal(KeyAt(before, Head, 10).Turn, KeyAt(after, Head, 20).Turn);
        Assert.True(KeyAt(after, Head, 50).IsPhysicsOff);
        Assert.Equal(KeyAt(before, Head, 10).Turn, after.Models[1].Now.Bones[1].Turn);
        Assert.Equal(0.5f, after.Models[1].Now.Morphs[1]);
        IsWhole(after);
    }

    /// <summary>On the first key as well, which stays the first.</summary>
    [Fact]
    public void Paste_AtTheBeginning()
    {
        var before = Small().Select(Head, 40);

        var after = KeyClipboard.Copy(before).Paste(before, 0, PasteKind.Same);

        Assert.Equal([0, 10, 20, 40], after.Frames(Head));
        Assert.Equal(KeyAt(before, Head, 40).Turn, KeyAt(after, Head, 0).Turn);
        IsWhole(after);
    }

    [Fact]
    public void Paste_BeyondTheLimit_IsRefused()
    {
        var before = Small().Select(Head, 10, 40);
        var copy = KeyClipboard.Copy(before);

        var error = Assert.Throws<EditException>(() => copy.Paste(before, KeyEdits.LastFrame - 29, PasteKind.Same));

        Assert.Contains("600,000", error.Message);
        Assert.Equal(KeyEdits.LastFrame, copy.Paste(before, KeyEdits.LastFrame - 30, PasteKind.Same).Frames(Head)[^1]);
        Assert.Throws<EditException>(() => copy.Paste(before, KeyEdits.LastFrame + 1, PasteKind.Same));
        Assert.Throws<EditException>(() => copy.Paste(before, -1, PasteKind.Same));
    }

    /// <summary>What was copied in one mode has no place in the other.</summary>
    [Fact]
    public void Paste_IntoTheOtherMode_IsRefused()
    {
        var model = Small().Select(Head, 10);
        var camera = Small().InCameraMode().Select(Camera, 10);

        Assert.Contains("モデル", Assert.Throws<EditException>(() => KeyClipboard.Copy(model).Paste(camera, 0, PasteKind.Same)).Message);
        Assert.Contains("カメラ", Assert.Throws<EditException>(() => KeyClipboard.Copy(camera).Paste(model, 0, PasteKind.Same)).Message);
        Assert.Throws<EditException>(() => KeyClipboard.Copy(camera).Paste(camera, 0, PasteKind.Mirrored));
    }

    /// <summary>A bone means one of a model that is there, or none: it would follow another one in another project.</summary>
    [Fact]
    public void Paste_KeepsWhatItFollows_OnlyWhereThatIs()
    {
        var before = Small().InCameraMode().Select(Camera, 10).Select(Hat, 5);
        var copy = KeyClipboard.Copy(before);

        var same = copy.Paste(before, 100, PasteKind.Same);
        Assert.Equal(new PmmBoneRef(5, 1), same.Camera.Single(k => k.Frame == 105).Follow);
        Assert.Equal(new PmmBoneRef(5, 2), same.Accessories[0].Keys.Single(k => k.Frame == 100).Parent);

        var other = copy.Paste(Named(before, 1, "一", "二", "三", "四"), 100, PasteKind.Same);
        Assert.Equal(PmmBoneRef.None, other.Camera.Single(k => k.Frame == 105).Follow);
        Assert.Equal(PmmBoneRef.None, other.Accessories[0].Keys.Single(k => k.Frame == 100).Parent);
        Assert.Empty(PmmCheck.Added(before, other));
        IsWhole(same);
    }

    [Fact]
    public void Mirrored_Keys()
    {
        var before = Named(Small(), 1, "センター", "左腕", "右腕", "左飾り");
        before = before.Select(Centre, 30).Select(Head, 10).Select(Foot, 25).Select(Hair, 0).Select(Angry, 10).Select(Display, 15);

        var after = KeyClipboard.Copy(before).Paste(before, 100, PasteKind.Mirrored, out var missing);

        Assert.Equal(["右飾り"], missing);
        var (centre, old) = (KeyAt(after, Centre, 130), KeyAt(before, Centre, 30));
        Assert.Equal((old.Move with { X = -old.Move.X }, new Quaternion(old.Turn.X, -old.Turn.Y, -old.Turn.Z, old.Turn.W)), (centre.Move, centre.Turn));
        Assert.Equal(old.Interpolation, centre.Interpolation);
        Assert.Equal(KeyAt(before, Head, 10).Turn, KeyAt(after, Foot, 110).Turn);
        Assert.Equal(new Vector3(-1, 2, 3), KeyAt(after, Head, 125).Move);
        Assert.All([Angry, Display, Hair], track => Assert.Equal(before.Frames(track), after.Frames(track)));
        IsWhole(after);

        // Back again it is what it was.
        var twice = KeyClipboard.Copy(after).Paste(after, 200, PasteKind.Mirrored);
        Assert.Equal((old.Move, old.Turn), (KeyAt(twice, Centre, 220).Move, KeyAt(twice, Centre, 220).Turn));
    }

    [Fact]
    public void OtherTrack_NeedsOneBone()
    {
        var before = Small().Select(Head, 10, 20).Select(Centre, 30).Select(Angry, 10);
        var copy = KeyClipboard.Copy(before);

        var after = copy.Paste(KeySelection.Bones(before, 1, [3], SelectMode.Only), 60, PasteKind.OtherTrack);
        Assert.Equal([0, 60, 70, 80], after.Frames(Hair));
        Assert.Equal([60, 70, 80], after.SelectedFrames(Hair));
        Assert.Equal([], after.SelectedFrames(Head));
        Assert.Equal(before.Frames(Angry), after.Frames(Angry));
        IsWhole(after);

        Assert.Contains("1つだけ", Assert.Throws<EditException>(() => copy.Paste(KeySelection.Bones(before, 1, [0, 3], SelectMode.Only), 60, PasteKind.OtherTrack)).Message);
        Assert.Throws<EditException>(() => copy.Paste(WithModel(before, 1, m => m with { Now = m.Now with { Bones = [.. m.Now.Bones.Select(b => b with { IsSelected = false })] } }), 60, PasteKind.OtherTrack));
    }

    /// <summary>The whole list, with the selection that each makes between 10 and 30.</summary>
    [Fact]
    public void Range_EachTarget()
    {
        var before = KeySelection.Bones(Small(), 1, [1, 3], SelectMode.Only).Select(Centre, 0).Select(Head, 40);
        var targets = KeyRanges.Targets(before, morph: 1);

        Assert.Equal(
            ["全ﾌﾚｰﾑ", "センター", "表示･IK･外親", "選択ﾎﾞｰﾝ", "選択表情", "全表情ﾌﾚｰﾑ", "全ボーンﾌﾚｰﾑ", "頭", "足ＩＫ", "髪", "笑い", "怒り"], targets.Select(t => t.Name));
        Check("全ﾌﾚｰﾑ", [30], [10, 20], [25], [10, 30], [15]);
        Check("センター", [0, 30], [40], [], [], []);
        Check("表示･IK･外親", [0], [40], [], [], [15]);
        Check("選択ﾎﾞｰﾝ", [0], [10, 20, 40], [], [], []);
        Check("選択表情", [0], [40], [], [10, 30], []);
        Check("全表情ﾌﾚｰﾑ", [0], [40], [], [10, 30], []);
        Check("全ボーンﾌﾚｰﾑ", [0, 30], [10, 20, 40], [25], [], []);
        Check("足ＩＫ", [0], [40], [25], [], []);
        Check("怒り", [0], [40], [], [10, 30], []);
        Assert.Empty(KeyRanges.Targets(before)[4].Tracks);

        void Check(string name, int[] centre, int[] head, int[] foot, int[] angry, int[] display)
        {
            var target = targets.Single(t => t.Name == name);
            foreach (var after in new[] { KeyRanges.Select(before, target, 10, 30), KeyRanges.Select(before, target, 30, 10) })
            {
                string[] expected = [.. new[] { centre, head, foot, angry, display }.Select(f => string.Join(",", f))];
                Assert.Equal([name, .. expected], [name, .. new[] { Centre, Head, Foot, Angry, Display }.Select(t => string.Join(",", after.SelectedFrames(t)))]);
                Assert.Same(before.Models[0], after.Models[0]);
            }
        }
    }

    /// <summary>Each row has one entry, also where the group above all others has several bones or an expression, or where there is none.</summary>
    [Fact]
    public void Range_EveryRowHasOneEntry()
    {
        Equal(["センター", "笑い", "怒り", "足ＩＫ"], ["頭", "髪"], new DisplayFrame("Root", "", true, [new(false, 0), new(false, 1), new(true, 0)]), new DisplayFrame("体", "", false, [new(false, 2), new(true, 1)]));
        Equal(["頭", "笑い", "センター"], ["足ＩＫ", "髪", "怒り"], new DisplayFrame("体", "", false, [new(false, 1), new(false, 0), new(true, 0)]));

        static void Equal(string[] inMmd, string[] ours, params DisplayFrame[] frames)
        {
            var document = WithModel(Small(), 1, m => m with { Data = WithBodies(m.Data!) });
            document.Models[1].Data!.DisplayFrames = frames;
            var single = KeyRanges.Targets(document).Where(t => t.Name is "センター" or "頭" or "足ＩＫ" or "髪" or "笑い" or "怒り").ToArray();
            Assert.Equal(inMmd, single.Where(t => t.IsInMmd).Select(t => t.Name));
            Assert.Equal(ours, single.Where(t => !t.IsInMmd).Select(t => t.Name));
        }
    }

    [Fact]
    public void Range_OfTheCamera_SelectsTheRowAnew()
    {
        var before = Small().InCameraMode().Select(Camera, 10).Select(Light, 11);
        var targets = KeyRanges.Targets(before);
        Assert.Equal(["カメラ", "照明", "セルフ影", "重力", "hat.x"], targets.Select(t => t.Name));

        var after = KeyRanges.Select(before, targets[0], 20, 40);

        Assert.Equal([30], after.SelectedFrames(Camera));
        Assert.Equal([11], after.SelectedFrames(Light));
    }

    [Fact]
    public void Columns_AllRowsThatAreShown()
    {
        var after = KeyRanges.SelectColumns(Small().Select(Head, 10).Select(Display, 0));

        Assert.Equal([0, 10], after.SelectedFrames(Head));
        Assert.Equal([0, 10], after.SelectedFrames(Angry));
        Assert.Equal([0], after.SelectedFrames(Smile));
        Assert.Equal([], after.SelectedFrames(Camera));
        Assert.Equal([], after.SelectedFrames(Head with { Owner = 0 }));
        var none = Small();
        Assert.Same(none, KeyRanges.SelectColumns(none));
    }

    [Fact]
    public void SelectAll_OfOneKind()
    {
        var after = KeyRanges.SelectAll(Small().Select(Head, 10), t => t.Kind == TrackKind.Morph);
        Assert.Equal([0, 10, 30], after.SelectedFrames(Angry));
        Assert.Equal([10], after.SelectedFrames(Head));
        Assert.Equal([], after.SelectedFrames(Centre));
    }

    /// <summary>All of a range on one frame: the last one is left. On the first frame it takes the place of the first key.</summary>
    [Fact]
    public void Scale_ToOneFrame()
    {
        var before = Free();

        var after = KeyBatches.Scale(before, 10, 20, 0.05m);

        Assert.Equal([0, 10, 30], after.Frames(Head));
        Assert.Equal(KeyAt(before, Head, 20).Turn, KeyAt(after, Head, 10).Turn);
        Assert.Equal([0, 15], after.Frames(Foot));
        IsWhole(after);

        after = KeyBatches.Scale(before, 0, 20, 0.01m);
        Assert.Equal([0, 20], after.Frames(Head));
        Assert.Equal(KeyAt(before, Head, 20).Turn, KeyAt(after, Head, 0).Turn);
        IsWhole(after);
    }

    /// <summary>What is behind the point goes, also where a double has a little less than what was typed: 100 × 0.29 is 28.999999999999996 there.</summary>
    [Fact]
    public void Scale_RoundsLikeMmd()
    {
        var before = WithModel(Free(), 1, m => m with { Bones = m.Bones.SetItem(1, [m.Bones[1][0], .. new[] { 13, 15, 110, 111 }.Select(f => m.Bones[1][1] with { Frame = f, Place = f })]) });

        // 3 × 0.29 = 0.87, 5 × 0.29 = 1.45, 3 × 1.35 = 4.05, 5 × 1.35 = 6.75
        Assert.Equal([0, 10, 11, 39, 40], KeyBatches.Scale(before, 10, 110, 0.29m).Frames(Head));
        Assert.Equal([0, 14, 16, 145, 146], KeyBatches.Scale(before, 10, 110, 1.35m).Frames(Head));
    }

    /// <summary>MMD lets the selection go also then. Here it would be a step for undo in which the user sees nothing move.</summary>
    [Fact]
    public void Scale_NothingMoves_IsTheSame()
    {
        var before = Free().Select(Head, 10);

        Assert.Same(before, KeyBatches.Scale(before, 0, 0, 1));
        Assert.Same(before, KeyBatches.Scale(before, 5, 25, 1));
        Assert.Same(before, KeyBatches.Scale(before, 100, 200, 3));
        Assert.NotSame(before, KeyBatches.Scale(before, 5, 25, 1.1m));
    }

    [Fact]
    public void Scale_WhatIsMeant()
    {
        var before = Free().Select(Head, 10).Select(Angry, 30);

        var after = KeyBatches.Scale(before, 5, 25, 2, KeyParts.Morphs);
        Assert.Equal([0, 15, 50], after.Frames(Angry));
        Assert.Same(before.Models[1].Bones[1].ToArray()[1], after.Models[1].Bones[1].ToArray()[1]);
        Assert.Equal(before.Frames(Display), after.Frames(Display));
        Assert.Equal(before.Frames(Camera), after.Frames(Camera));

        after = KeyBatches.Scale(before, 5, 25, 2, KeyParts.Display);
        Assert.Equal([0, 25, 70], after.Frames(Display));
        Assert.Equal([10], after.SelectedFrames(Head));

        after = KeyBatches.Scale(before.InCameraMode(), 5, 25, 2);
        Assert.Equal([0, 15, 50], after.Frames(Camera));
        Assert.Equal([0, 17], after.Frames(Light));
        Assert.Equal([0, 5, 45], after.Frames(Hat));
        Assert.Equal(before.Frames(Head), after.Frames(Head));
        Assert.Same(before, KeyBatches.Scale(before, 5, 25, 2, KeyParts.None));
    }

    [Fact]
    public void Scale_WhatCannotBe_IsRefused()
    {
        var before = Small();
        foreach (var (from, to, factor) in new (int, int, decimal)[] { (-1, 5, 2), (0, KeyEdits.LastFrame + 1, 2), (0, 5, 0), (0, 5, -1), (0, 20, 1.1m), (0, 5, decimal.MaxValue), (0, KeyEdits.LastFrame, KeyEdits.LastFrame) })
        {
            Assert.NotEmpty(Assert.Throws<EditException>(() => KeyBatches.Scale(before, from, to, factor)).Message);
        }

        Assert.Contains("600,000", Assert.Throws<EditException>(() => KeyBatches.Scale(before, 0, 20, 1.1m)).Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(40)]
    [InlineData(1000)]
    public void InsertThenRemove_IsTheSame(int frame)
    {
        var before = At(Free(), frame);
        foreach (var (parts, moved, other) in new[] { (KeyParts.Bones, Head, Angry), (KeyParts.Morphs, Angry, Head) })
        {
            var inserted = KeyBatches.InsertFrame(before, frame, parts);
            Assert.Equal(before.Frames(moved).Select(f => f >= frame && f > 0 ? f + 1 : f), inserted.Frames(moved));
            Assert.Equal(before.Frames(other), inserted.Frames(other));
            Assert.Equal(before.Frames(Display), inserted.Frames(Display));
            IsWhole(inserted);

            var after = KeyBatches.RemoveFrame(inserted, frame, parts);
            Assert.Empty(PmmCompare.Differences(before, WithModel(after, 1, m => m with { LastFrame = before.Models[1].LastFrame })));
        }
    }

    [Fact]
    public void Insert_AtTheLimit_IsRefused()
    {
        var before = Small();
        Assert.Contains("600,000", Assert.Throws<EditException>(() => KeyBatches.InsertFrame(before, 30, KeyParts.Bones)).Message);
        Assert.Equal([0, 10, 31], KeyBatches.InsertFrame(before, 30, KeyParts.Morphs).Frames(Angry));
    }

    [Fact]
    public void Remove_AtTheBeginning()
    {
        var before = WithModel(Free(), 1, m => m with { Bones = m.Bones.SetItem(1, [m.Bones[1][0], m.Bones[1][1] with { Frame = 1 }, m.Bones[1][2]]) });

        var after = KeyBatches.RemoveFrame(before, 0, KeyParts.Bones);

        Assert.Equal([0, 19], after.Frames(Head));
        Assert.Equal(KeyAt(before, Head, 1).Turn, KeyAt(after, Head, 0).Turn);
        Assert.Equal([0, 29], after.Frames(Centre));
        Assert.Equal(KeyAt(before, Centre, 0), KeyAt(after, Centre, 0));
        IsWhole(after);
    }

    /// <summary>At each frame all is as before, within what the task allows; also with 物理オフ, IK and parents.</summary>
    [Fact]
    public void RemoveNeedless_KeepsTheMotion()
    {
        var before = WithModel(Free(), 1, m =>
        {
            var (bone, morph, shown) = (m.Bones[1][1], m.Morphs[1][1], m.Display[1]);
            int[] frames = [5, 10, 15, 20, 30, 31, 40, 45, 50, 60];
            return m with
            {
                Bones = m.Bones.SetItem(1, [m.Bones[1][0], .. frames.Select((f, i) => bone with { Frame = f, Place = f, Turn = Turn(i is > 3 and < 7 ? 0.4f : 0.1f), IsPhysicsOff = i == 8 })]),
                Morphs = m.Morphs.SetItem(1, [m.Morphs[1][0], .. frames.Select((f, i) => morph with { Frame = f, Place = f, Weight = i > 5 ? 0.7f : 0.2f })]),
                Display = [m.Display[0], .. frames.Select((f, i) => shown with { Frame = f, Place = f, IsVisible = i % 5 > 1 })],
            };
        }).Select(Head, 10, 60);

        var after = KeyBatches.RemoveNeedless(before, out var removed);

        Assert.Equal([0, 5, 20, 30, 40, 45, 50, 60], after.Frames(Head));
        Assert.Equal([0, 5, 31, 40, 60], after.Frames(Angry));
        Assert.Equal(before.Models.SelectMany(m => m.Bones.Select(k => k.Length)).Sum() + before.Models.Sum(m => m.Morphs.Sum(k => k.Length) + m.Display.Length) - removed,
            after.Models.SelectMany(m => m.Bones.Select(k => k.Length)).Sum() + after.Models.Sum(m => m.Morphs.Sum(k => k.Length) + m.Display.Length));
        Assert.Empty(after.SelectedFrames(Head));
        var (old, now) = (new NowValues(before), new NowValues(after));
        for (var frame = 0; frame <= 70; frame++)
        {
            for (var bone = 0; bone < 4; bone++)
            {
                var (a, b) = (old.Bone(1, bone, frame), now.Bone(1, bone, frame));
                Assert.InRange((a.Move - b.Move).Length() + (a.Turn - b.Turn).Length(), 0, 0.001f);
                Assert.Equal((frame, bone, a.IsPhysicsOff), (frame, bone, b.IsPhysicsOff));
            }

            Assert.InRange(MathF.Abs(old.Morph(1, 1, frame) - now.Morph(1, 1, frame)), 0, 0.0001f);
            Assert.Equal((frame, old.Display(1, frame).IsVisible, string.Join(",", old.Display(1, frame).Ik)), (frame, now.Display(1, frame).IsVisible, string.Join(",", now.Display(1, frame).Ik)));
        }

        IsWhole(after);

        // Nothing is left that could go, and then nothing at all is done.
        Assert.Same(after, KeyBatches.RemoveNeedless(after, out removed));
        Assert.Equal(0, removed);
    }

    [Fact]
    public void Correct_OnlySelectedKeys()
    {
        var before = Small().Select(Centre, 30).Select(Angry, 10);

        var after = KeyCorrections.Correct(before, new Vector3(2, 1, 1), new Vector3(0, 0, 1), Vector3.One, Vector3.Zero);
        Assert.Equal((new Vector3(6, 1, 7), KeyAt(before, Centre, 30).Turn), (KeyAt(after, Centre, 30).Move, KeyAt(after, Centre, 30).Turn));
        Assert.Equal(KeyAt(before, Centre, 0), KeyAt(after, Centre, 0));
        Assert.Equal(before.Models[1].Morphs, after.Models[1].Morphs);

        after = KeyCorrections.CorrectMorphs(before, 3, -0.25f);
        Assert.Equal([0, 1.25f, 0.25f], after.Models[1].Morphs[1].Select(k => k.Weight));
        Assert.Same(before, KeyCorrections.Correct(before, Vector3.One, Vector3.Zero, Vector3.One, Vector3.Zero));
        Assert.Contains("何も変えませんでした", Assert.Throws<EditException>(() => KeyCorrections.CorrectMorphs(before, float.MaxValue, float.MaxValue)).Message);
    }

    [Fact]
    public void CorrectCamera_StaysWithinWhatThePanelTakes()
    {
        var before = Small().InCameraMode().Select(Camera, 10, 30);
        Assert.All(KeyCorrections.CorrectCamera(before, CameraCorrection.None with { ViewAngle = (10, 0) }).Camera.Skip(1), k => Assert.Equal(125, k.ViewAngle));
        Assert.All(KeyCorrections.CorrectCamera(before, CameraCorrection.None with { ViewAngle = (0, -5) }).Camera.Skip(1), k => Assert.Equal(1, k.ViewAngle));
        Assert.Same(before, KeyCorrections.CorrectCamera(before, CameraCorrection.None));
    }

    /// <summary>What goes along with another one is not moved twice.</summary>
    [Fact]
    public void CentreBias_MovesTheWholeOnce()
    {
        var data = new ModelData
        {
            Name = "体",
            Bones =
            [
                new Bone { Name = "全ての親", Flags = BoneFlags.Movable }, new Bone { Name = "センター", Flags = BoneFlags.Movable, Parent = 0 }, new Bone { Name = "左足ＩＫ", Flags = BoneFlags.Movable, Parent = 0 },
                new Bone { Name = "頭", Parent = 1 },
            ],
        };
        var before = WithModel(Small(), 1, m => m with { Data = data, BoneNames = [.. data.Bones.Select(b => (Cp932Text)b.Name)] });
        var by = new Vector3(1, 2, 3);

        Assert.Equal([1, 2], Moved(before.Select(Centre with { Item = 1 }, 0).Select(Bone(2), 0).Select(Bone(3), 0)));
        Assert.Equal([0], Moved(before.Select(Bone(0), 0).Select(Bone(1), 0).Select(Bone(2), 0).Select(Bone(3), 0)));
        Assert.Equal([], Moved(before.Select(Bone(3), 0)));
        Assert.Equal([0], Moved(Named(before, 1, "センター", "左腕", "左つま先ＩＫ", "頭").Select(Bone(0), 0).Select(Bone(2), 0)));

        int[] Moved(PmmDocument document)
        {
            var after = KeyCorrections.AddCentreBias(document, by);
            return [.. Enumerable.Range(0, 4).Where(i => document.Models[1].Bones[i][0].Move + by == after.Models[1].Bones[i][0].Move)];
        }
    }

    /// <summary>One step back brings back everything, and one forward makes it again.</summary>
    [Fact]
    public void EachBatch_IsOneUndo()
    {
        var model = At(Free(), 60).Select(Head, 10, 20).Select(Centre, 30).Select(Angry, 10).Select(Display, 15);
        var repeated = WithModel(model, 1, m => m with { Morphs = m.Morphs.SetItem(1, [.. m.Morphs[1].Select(k => k with { Weight = 1 })]) });
        var camera = model.InCameraMode().Select(Camera, 10).Select(Hat, 5);
        foreach (var (name, before, change) in new (string, PmmDocument, Func<PmmDocument, PmmDocument>)[]
        {
            ("ペースト", model, d => KeyClipboard.Copy(d).Paste(d, 60, PasteKind.Same)), ("反転ペースト", model, d => KeyClipboard.Copy(d).Paste(d, 60, PasteKind.Mirrored)),
            ("カメラのペースト", camera, d => KeyClipboard.Copy(d).Paste(d, 60, PasteKind.Same)), ("拡大", model, d => KeyBatches.Scale(d, 0, 20, 2)), ("縮小", camera, d => KeyBatches.Scale(d, 0, 20, 0.5m)),
            ("挿入", model, d => KeyBatches.InsertFrame(d, 5, KeyParts.Bones)), ("削除", model, d => KeyBatches.RemoveFrame(d, 5, KeyParts.Morphs)),
            ("不要", repeated, d => KeyBatches.RemoveNeedless(d, out _)), ("補正", model, d => KeyCorrections.Correct(d, new Vector3(2), default, Vector3.One, default)),
            ("表情補正", model, d => KeyCorrections.CorrectMorphs(d, 2, 0)), ("カメラ補正", camera, d => KeyCorrections.CorrectCamera(d, CameraCorrection.None with { Distance = (2, 0) })),
            ("バイアス", model, d => KeyCorrections.AddCentreBias(d, Vector3.One)),
        })
        {
            var session = new EditSession(before);
            session.Do(name, change);
            var after = session.Document;
            Assert.NotSame(before, after);
            IsWhole(after, name);
            Assert.True(session.Undo(), name);
            Assert.Same(before, session.Document);
            Assert.False(session.Undo(), name);
            Assert.True(session.Redo(), name);
            Assert.Same(after, session.Document);
        }
    }
}
