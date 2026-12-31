using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>Which bone or expression of another model a copied one goes to, when its name is one that a project cannot have, or that several have. No key may land on a wrong one.</summary>
public sealed class PasteNameTests
{
    /// <summary>The first model has <paramref name="to"/>, the second, which is worked on, <paramref name="from"/>: in the model files. The project has what it can write.</summary>
    private static PmmDocument Two(string[] from, string[] to) => WithFile(WithFile(Small(), 1, from), 0, to);

    private static PmmDocument WithFile(PmmDocument document, int place, string[] bones, string[]? morphs = null)
    {
        var data = new ModelData { Name = "人形", Bones = [.. bones.Select(b => new Bone { Name = b })], Morphs = [.. (morphs ?? ["笑い", "怒り"]).Select(m => new Morph { Name = m, Panel = 1 })] };
        var (boneNames, morphNames) = ProjectNames.Of(data);
        return WithModel(document, place, m => m with { Data = data, BoneNames = boneNames, MorphNames = morphNames, IkBones = [2] });
    }

    /// <summary>As if the file of the model were gone.</summary>
    private static PmmDocument WithoutFile(PmmDocument document, int place) => WithModel(document, place, m => m with { Data = null });

    private static PmmDocument On(PmmDocument document, int model) => document with { View = document.View with { SelectedModel = model } };

    /// <summary>The key of the head at 10 and that of the foot at 25, pasted at 100 into the first model.</summary>
    private static PmmDocument Pasted(PmmDocument before, out string[] missing)
    {
        var after = KeyClipboard.Copy(before.Select(Head, 10).Select(Foot, 25)).Paste(On(before, 0), 100, PasteKind.Same, out var names);
        missing = [.. names];
        IsWhole(after);
        return after;
    }

    /// <summary>For each bone of the first model the frames from 100 on.</summary>
    private static string Arrived(PmmDocument after, int model = 0) =>
        string.Join(" ", after.Models[model].Bones.Select(keys => string.Join(",", keys.Where(k => k.Frame is >= 100 and < 1000).Select(k => k.Frame))).Select(f => f.Length == 0 ? "-" : f));

    [Fact]
    public void Paste_GoesByTheNamesOfTheModelFiles()
    {
        var before = Two(["センター", "头发1", "飘带1", "髪"], ["センター", "飘带1", "头发1", "髪"]);
        Assert.Equal(before.Models[0].BoneNames[1], before.Models[0].BoneNames[2]);

        Assert.Equal("- 115 100 -", Arrived(Pasted(before, out var missing)));
        Assert.Empty(missing);

        // One of them is not there.
        Assert.Equal("- 115 - -", Arrived(Pasted(Two(["センター", "头发1", "飘带1", "髪"], ["センター", "飘带1", "腿1", "髪"]), out missing)));
        Assert.Equal(["头发1"], missing);
    }

    /// <summary>MMD writes such a name as an empty one, and a model file can have none itself.</summary>
    [Fact]
    public void Paste_EmptyNames_GoNowhere()
    {
        Assert.Equal("- - 115 -", Arrived(Pasted(Two(["センター", "", "頭", "髪"], ["", "", "頭", ""]), out var missing)));
        Assert.Equal(["（名前なし）"], missing);

        // In its own model each goes back to where it was.
        var before = Two(["センター", "", "", "髪"], ["センター"]).Select(Foot, 25);
        Assert.Equal("- - 100 -", Arrived(KeyClipboard.Copy(before).Paste(before, 100, PasteKind.Same), 1));
    }

    [Fact]
    public void Paste_EqualNames_OneByOne()
    {
        Assert.Equal("100 - - 115", Arrived(Pasted(Two(["センター", "腕", "腕", "髪"], ["腕", "センター", "髪", "腕"]), out var missing)));
        Assert.Empty(missing);

        Assert.Equal("100 - - -", Arrived(Pasted(Two(["センター", "腕", "腕", "髪"], ["腕", "センター", "髪", "頭"]), out missing)));
        Assert.Equal(["腕"], missing);

        // The second one stays the second, also when the first was not copied.
        var before = Two(["センター", "腕", "腕", "髪"], ["腕", "センター", "髪", "腕"]);
        Assert.Equal("- - - 100", Arrived(KeyClipboard.Copy(before.Select(Foot, 25)).Paste(On(before, 0), 100, PasteKind.Same)));
    }

    /// <summary>Then only the names of the project are known. One that can mean several is not guessed.</summary>
    [Fact]
    public void Paste_WithoutTheModelFile_GuessesNothing()
    {
        string[] from = ["センター", "头发1", "頭", "髪"], to = ["頭", "飘带1", "センター", "髪"];
        foreach (var without in new[] { 0, 1 })
        {
            Assert.Equal("115 - - -", Arrived(Pasted(WithoutFile(Two(from, to), without), out var missing)));
            Assert.Equal([without == 0 ? "头发1" : "（名前なし）"], missing);
        }

        Assert.Equal("- - 100 -", Arrived(Pasted(WithoutFile(Two(["センター", "腕", "頭", "髪"], ["頭", "頭", "腕", "髪"]), 0), out var twice)));
        Assert.Equal(["頭"], twice);
        Assert.Throws<EditException>(() => Pasted(WithoutFile(Two(["センター", "腕", "腕", "髪"], ["腕", "腕", "頭", "髪"]), 1), out _));

        // The model itself is still the same one.
        var before = WithoutFile(Two(from, to), 1).Select(Head, 10);
        Assert.Equal("- 100 - -", Arrived(KeyClipboard.Copy(before).Paste(before, 100, PasteKind.Same), 1));
    }

    [Fact]
    public void Paste_Expressions_AsBones()
    {
        var before = WithFile(WithFile(Small(), 1, ["センター", "頭", "足ＩＫ", "髪"], ["脸红", "发怒"]), 0, ["センター", "頭", "足ＩＫ", "髪"], ["发怒", "眨眼"]);
        TrackRef first = new(TrackKind.Morph, 1, 0), second = new(TrackKind.Morph, 1, 1);

        var after = KeyClipboard.Copy(before.Select(first, 0).Select(second, 10)).Paste(On(before, 0), 100, PasteKind.Same, out var missing);

        Assert.Equal(["脸红"], missing);
        Assert.Contains(110, after.Frames(new TrackRef(TrackKind.Morph, 0, 0)));
        Assert.DoesNotContain(after.Frames(new TrackRef(TrackKind.Morph, 0, 1)), f => f is >= 100 and < 1000);
    }

    [Fact]
    public void Mirrored_GoesToItsOwnPartner()
    {
        var before = WithFile(Small(), 1, ["右头1", "左头1", "左发1", "右发1"]).Select(Head, 10).Select(Foot, 25);
        Assert.Equal("100 - - 115", Arrived(Mirrored(before, out var missing), 1));
        Assert.Empty(missing);

        // Nobody knows which of the two on the right it is.
        Assert.Throws<EditException>(() => Mirrored(WithoutFile(before, 1), out _));

        // Of equal names the second goes to the second.
        before = WithFile(Small(), 1, ["右腕", "左腕", "左腕", "右腕"]).Select(Head, 10).Select(Foot, 25);
        Assert.Equal("100 - - 115", Arrived(Mirrored(before, out _), 1));

        // MMD's empty name can hide a side.
        before = WithModel(WithoutFile(WithFile(Small(), 1, ["センター", "左腕", "髪", "右腕"]), 1), 1, m => m with { BoneNames = m.BoneNames.SetItem(2, "") });
        Assert.Equal("- - - 100", Arrived(Mirrored(before.Select(Head, 10).Select(Foot, 25), out missing), 1));
        Assert.Single(missing);

        static PmmDocument Mirrored(PmmDocument before, out string[] missing)
        {
            var after = KeyClipboard.Copy(before).Paste(before, 100, PasteKind.Mirrored, out var names);
            missing = [.. names];
            return after;
        }
    }

    /// <summary>What a key of the display says of an IK belongs to that bone, and not to another one with "?".</summary>
    [Fact]
    public void Paste_IkAndParents_GoByTheRealNames()
    {
        TrackRef display = new(TrackKind.Display, 1, 0);
        var before = Two(["センター", "頭", "脚ＩＫ头", "髪"], ["センター", "脚ＩＫ发", "脚ＩＫ头", "髪"]);
        before = WithModel(before, 0, m => m with { IkBones = [1, 2] }).Select(display, 15);
        Assert.False(before.Models[1].Display.Single(k => k.Frame == 15).Ik.Single());

        var after = KeyClipboard.Copy(before).Paste(On(before, 0), 100, PasteKind.Same);

        Assert.Equal([true, false], after.Models[0].Display.Single(k => k.Frame == 100).Ik);
    }

    /// <summary>The numbers of such a key are counted from that bone, so the user has to know when it is not there.</summary>
    [Fact]
    public void Paste_TellsWhatFollowsNothingMore()
    {
        TrackRef camera = new(TrackKind.Camera, 0, 0), hat = new(TrackKind.Accessory, 0, 0), display = new(TrackKind.Display, 1, 0);
        var before = Small();
        var copy = KeyClipboard.Copy(before.InCameraMode().Select(camera, 10).Select(hat, 5));
        copy.Paste(before.InCameraMode(), 100, PasteKind.Same, out var missing, out var loose);
        Assert.Empty(missing);
        Assert.Empty(loose);

        var after = copy.Paste((before with { Models = [before.Models[0]] }).InCameraMode(), 100, PasteKind.Same, out missing, out loose);
        Assert.Empty(missing);
        Assert.Equal(["カメラ", "hat.x"], loose);
        Assert.Equal(PmmBoneRef.None, after.Camera.Single(k => k.Frame == 105).Follow);

        // A key that followed nothing before is not meant.
        KeyClipboard.Copy(before.InCameraMode().Select(camera, 30)).Paste((before with { Models = [] }).InCameraMode(), 100, PasteKind.Same, out _, out loose);
        Assert.Empty(loose);

        KeyClipboard.Copy(before.Select(display, 15)).Paste(On(before, 0), 100, PasteKind.Same, out _, out loose);
        Assert.Equal(["表示・IK・外親"], loose);
    }

    /// <summary>The model that is followed has the same number, but its bone stands elsewhere in the list now, or two of them look the same in the project.</summary>
    [Fact]
    public void Paste_FollowsTheSameBone()
    {
        TrackRef camera = new(TrackKind.Camera, 0, 0);
        var before = WithFile(Small(), 1, ["センター", "头发1", "飘带1", "髪"]).InCameraMode();
        var copy = KeyClipboard.Copy(before.Select(camera, 10));

        var after = copy.Paste(WithFile(before, 1, ["センター", "飘带1", "头发1", "髪"]), 100, PasteKind.Same, out _, out var loose);

        Assert.Empty(loose);
        Assert.Equal(new PmmBoneRef(5, 2), after.Camera.Single(k => k.Frame == 100).Follow);
    }

    /// <summary>A file can say that a model is worked on though it has none.</summary>
    [Theory]
    [InlineData(PasteKind.Same)]
    [InlineData(PasteKind.Mirrored)]
    [InlineData(PasteKind.OtherTrack)]
    public void Paste_WithoutAModel_IsRefused(PasteKind kind)
    {
        var copy = KeyClipboard.Copy(Small().Select(Head, 10));

        Assert.Contains("モデルがありません", Assert.Throws<EditException>(() => copy.Paste(Small() with { Models = [] }, 0, kind)).Message);
        Assert.Contains("モデルがありません", Assert.Throws<EditException>(() => copy.Paste(On(Small(), 7), 0, kind)).Message);
    }

    [Fact]
    public void Pose_GoesByTheNamesOfTheModelFiles()
    {
        var before = Posed(Two(["センター", "头发1", "腕", "腕"], ["腕", "飘带1", "头发1", "腕"]));

        var after = PoseCopy.Of(before, 1, [1, 2, 3]).Paste(before, 0, isMirrored: false, out var missing);
        Assert.Empty(missing);
        Assert.Equal([2, 0, 1, 3], Moves(after, 0));

        after = PoseCopy.Of(before, 1, [1, 2]).Paste(WithoutFile(before, 0), 0, isMirrored: false, out missing);
        Assert.Same(before.Models[1], after.Models[1]);
        Assert.Equal(["头发1", "腕"], missing);
        Assert.Equal([0, 0, 0, 0], Moves(after, 0));

        // Mirrored, each to its own partner.
        before = Posed(WithFile(Small(), 1, ["右头1", "左头1", "左发1", "右发1"]));
        after = PoseCopy.Of(before, 1, [1, 2]).Paste(before, 1, isMirrored: true, out missing);
        Assert.Empty(missing);
        Assert.Equal([-1, 1, 2, -2], Moves(after, 1));

        static PmmDocument Posed(PmmDocument document) => Enumerable.Range(0, 4).Aggregate(document, (d, bone) => PoseEdits.SetBone(d, 1, bone, new Vector3(bone, 0, 0), Quaternion.Identity));

        static float[] Moves(PmmDocument document, int model) => [.. document.Models[model].Now.Bones.Select(b => b.Move.X)];
    }
}
