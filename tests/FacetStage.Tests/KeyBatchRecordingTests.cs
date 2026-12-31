using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.EditRuleTests;

namespace FacetStage.Tests;

/// <summary>Whether copying, selecting ranges and changing many keys at once do what MMD did in the recordings: the whole project is compared.</summary>
public sealed class KeyBatchRecordingTests
{
    private static readonly Vector3 Two = new(1.5f, 2, -1), Tenths = new(0.1f, 0.2f, 0.3f), Angles = new(0.5f, 1.5f, 2), Tens = new(10, 20, 30);

    private static readonly Dictionary<string, Func<EditRecording, IEnumerable<(string File, PmmDocument Ours)>>> Operations = new()
    {
        ["paste"] = r => [("after", Pasted(Opened(r.Before), PasteKind.Same))],
        ["paste_mirror"] = r => [("after", Pasted(Opened(r.Before), PasteKind.Mirrored))],
        ["paste_other_frame"] = r => [("after", KeyClipboard.Copy(JustHeadAndNeck(Opened(r.Before))).Paste(SelectBone(JustHeadAndNeck(Opened(r.Before)), "上半身"), 40, PasteKind.OtherTrack))],
        ["paste_model"] = ToAnotherModel,
        ["scene_paste"] = Scene,
        ["column_select"] = r => [("after", KeyRanges.SelectColumns(Opened(r.Before)))],
        ["range_model"] = Ranges,
        ["range_camera"] = CameraRanges,
        ["columns"] = Columns,
        ["columns_camera"] = CameraColumns,
        ["scale_shrink"] = r => [("after", KeyBatches.Scale(Opened(r.Before), 10, 30, 0.75m))],
        ["scale_grow"] = r => [("after", KeyBatches.Scale(Opened(r.Before), 10, 30, 1.35m))],
        ["remove_needless"] = Needless,
        ["correct"] = r =>
        [
            ("after", KeyCorrections.Correct(Opened(r.Before), Two, Tenths, Angles, Tens)),
            ("after_2", KeyCorrections.CorrectMorphs(r.After, 1.5f, 0.1f)),
        ],
        ["correct_camera"] = r => [("after", KeyCorrections.CorrectCamera(Opened(r.Before), new CameraCorrection((Two, Tenths), (Angles, Tens), (2, 5), (1.5f, 3))))],
        ["centre_bias"] = r => [("after", KeyCorrections.AddCentreBias(Opened(r.Before), new Vector3(1, 2, 3)))],
        ["control_batch"] = r => [("after", Opened(r.Before))],
    };

    public static TheoryData<string> Names => [.. Operations.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Batches_MatchMmd(string name)
    {
        var recording = EditRecordings.Get(name);
        foreach (var (file, ours) in Operations[name](recording))
        {
            Same(recording.Project(file), WithLastBitsOf(name, recording.Project(file), ours), file);
        }
    }

    /// <summary>MMD computes angles in degrees in another order than this program, so the turns of the corrected keys differ in the last bits. All else, and all other recordings, have to be the same.</summary>
    internal static PmmDocument WithLastBitsOf(string name, PmmDocument expected, PmmDocument ours) => name is not ("correct" or "correct_camera") ? ours : ours with
    {
        Models = [.. ours.Models.Zip(expected.Models, (model, its) => model with
        {
            Bones = [.. model.Bones.Zip(its.Bones, (keys, other) => keys.Length != other.Length ? keys
                : [.. keys.Zip(other, (key, that) => (key.Turn - that.Turn).Length() < 2e-7f ? key with { Turn = that.Turn } : key)])],
        })],
        Camera = ours.Camera.Length != expected.Camera.Length ? ours.Camera
            : [.. ours.Camera.Zip(expected.Camera, (key, that) => (key.Angle - that.Angle).Length() < 2e-7f ? key with { Angle = that.Angle } : key)],
    };

    /// <summary>The list has the same entries in the same order, so the number in a file means the same: 観察.md of the recording names them.</summary>
    [Fact]
    public void Targets_AreThoseOfMmd()
    {
        var before = EditRecordings.Get("range_model").Before;

        var names = KeyRanges.Targets(before).Select(t => t.Name).ToArray();

        // Behind them those that no row of MMD has.
        Assert.Equal([.. Enumerable.Range(0, names.Length).Select(i => i < 103)], KeyRanges.Targets(before).Select(t => t.IsInMmd));
        Assert.Equal(["全ﾌﾚｰﾑ", "センター", "表示･IK･外親", "選択ﾎﾞｰﾝ", "選択表情", "全表情ﾌﾚｰﾑ"], names[..6]);
        Assert.Equal(["あ", "い", "う", "お", "にやり", "まばたき", "はぅ", "笑い", "ウィンク", "真面目", "困る", "にこり", "怒り", "上", "下"], names[6..21]);
        Assert.Equal(("全ボーンﾌﾚｰﾑ", "ﾈｸﾀｲＩＫ", "上半身", "右足首"), (names[21], names[22], names[29], names[102]));
        Assert.Equal(["カメラ", "照明", "セルフ影", "重力", "negi.x", "nekomimi.x"], KeyRanges.Targets(EditRecordings.Get("range_camera").Before).Select(t => t.Name));
    }

    /// <summary>What was read out of MMD's own list, entry by entry: its first 200. IA has two bones above all groups, and the second one is not there; ours has it behind all that MMD has.</summary>
    [Theory]
    [InlineData("ia", "センター")]
    [InlineData("v4x", null)]
    public void Targets_AreThoseOfMmd_OneByOne(string name, string? leftOut)
    {
        var document = PmmFiles.Read(File.ReadAllBytes(EditRecordings.MoreFile($@"range_order\{name}.pmm")));
        var recorded = File.ReadAllLines(EditRecordings.MoreFile($@"range_order\{name}_items.txt")).Select(line => line.Split(':', 2)).ToArray();
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"{i}"), recorded.Select(item => item[0]));
        Assert.SkipWhen(document.Models[0].Data is null, $"モデル「{document.Models[0].File.Text}」が、このPCにありません。");

        // They were saved in camera mode.
        document = document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } };
        var ours = KeyRanges.Targets(document);

        Assert.Equal(recorded.Select(item => item[1]), ours.Where(target => target.IsInMmd).Take(200).Select(target => target.Name));
        Assert.Equal(leftOut is null ? [] : [leftOut], ours.SkipWhile(target => target.IsInMmd).Select(target => target.Name).Where(target => target == leftOut));
        Assert.DoesNotContain(ours.SkipWhile(target => target.IsInMmd), target => target.IsInMmd);
    }

    /// <summary>What FacetStage makes of the first edit of a recording.</summary>
    internal static PmmDocument First(string name, EditRecording recording) => Operations[name](recording).First().Ours;

    private static PmmDocument Pasted(PmmDocument document, PasteKind kind) => KeyClipboard.Copy(document).Paste(document, document.Settings.CurrentFrame, kind);

    private static PmmDocument JustHeadAndNeck(PmmDocument document)
    {
        var place = document.View.SelectedModel;
        return SelectOnly(document, "首", 17).Select(new TrackRef(TrackKind.Bone, place, NowOf(document, "頭").Item), 12);
    }

    private static IEnumerable<(string, PmmDocument)> ToAnotherModel(EditRecording recording)
    {
        var before = Opened(recording.Before);
        var after = KeyClipboard.Copy(before).Paste(before with { View = before.View with { SelectedModel = 1 } }, 40, PasteKind.Same, out var missing);
        Assert.Equal(["右髪ＩＫ", "真面目"], missing);
        yield return ("after", after);
    }

    private static IEnumerable<(string, PmmDocument)> Scene(EditRecording recording)
    {
        var before = Opened(recording.Before);
        before = KeySelection.Keys(before, [.. AllTracks(before).Where(t => t.Kind >= TrackKind.Camera)], 9, 13, SelectMode.Only);
        var copy = KeyClipboard.Copy(before);
        yield return ("after", copy.Paste(before with { AccessoryPanel = before.AccessoryPanel with { Selected = 1 } }, 40, PasteKind.Same));
    }

    private static PmmDocument Selected(PmmDocument document, int target, bool isAlone, int place = 0)
    {
        document = document with { Settings = document.Settings with { Ranges = document.Settings.Ranges!.Value.SetItem(place, (document.Models[place].Number, target)) } };
        return KeyRanges.Select(isAlone ? KeySelection.None(document) : document, KeyRanges.Targets(document)[target], 10, 20);
    }

    private static IEnumerable<(string, PmmDocument)> Ranges(EditRecording recording)
    {
        var before = Opened(recording.Before);
        var alone = before;
        foreach (var (file, target) in new[] { ("after", 0), ("after_2", 1), ("after_3", 2), ("after_4", 3), ("after_5", 4), ("after_6", 5), ("after_7", 21), ("after_8", 29) })
        {
            yield return (file, alone = Selected(alone, target, isAlone: true));
        }

        var added = Selected(before, 29, isAlone: false);
        yield return ("after_9", added);
        yield return ("after_10", added = Selected(added, 1, isAlone: false));
        yield return ("after_11", Selected(added, KeyRanges.Targets(before).Index().Single(t => t.Item.Name == "下半身").Index, isAlone: false));
        yield return ("after_12", Selected(before, 0, isAlone: false));
    }

    private static IEnumerable<(string, PmmDocument)> CameraRanges(EditRecording recording)
    {
        var document = Opened(recording.Before);
        foreach (var (file, targets) in new (string, int[])[] { ("after", [0]), ("after_3", [1, 2]), ("after_5", [4]), ("after_6", [5]), ("after_7", [3]) })
        {
            foreach (var target in targets)
            {
                document = KeyRanges.Select(document, KeyRanges.Targets(document)[target], 30, 60);
            }

            // MMD writes the row that was chosen here over the one of the model that was last worked on (after_3: 2, after_5: 4). That is not copied: the model would lose its own.
            yield return (file, document with { Settings = document.Settings with { Ranges = recording.Project(file).Settings.Ranges } });
        }
    }

    private static PmmDocument At(PmmDocument document, int frame) => new NowValues(document).At(frame);

    private static IEnumerable<(string, PmmDocument)> Columns(EditRecording recording)
    {
        var document = KeyBatches.RemoveFrame(At(Opened(recording.Before), 90), 90, KeyParts.Morphs);
        document = KeyBatches.RemoveFrame(At(document, 80), 80, KeyParts.Bones);
        document = KeyBatches.InsertFrame(At(document, 60), 60, KeyParts.Morphs);
        yield return ("after", document = KeyBatches.InsertFrame(At(document, 40), 40, KeyParts.Bones));
        yield return ("after_2", KeyBatches.RemoveFrame(At(document, 0), 0, KeyParts.Bones));
    }

    private static IEnumerable<(string, PmmDocument)> CameraColumns(EditRecording recording)
    {
        var document = KeyBatches.RemoveFrame(At(Opened(recording.Before), 80), 80, KeyParts.Bones);
        yield return ("after", document = KeyBatches.InsertFrame(At(document, 40), 40, KeyParts.Bones));
        document = KeyBatches.RemoveFrame(At(document, 80), 80, KeyParts.Morphs);
        yield return ("after_2", KeyBatches.InsertFrame(At(document, 40), 40, KeyParts.Morphs));
    }

    private static IEnumerable<(string, PmmDocument)> Needless(EditRecording recording)
    {
        yield return ("after", KeyBatches.RemoveNeedless(Opened(recording.Before), out var removed));
        Assert.Equal(6, removed);
        var all = KeySelection.AllBones(recording.After, 0);
        yield return ("after_2", KeyBatches.RemoveNeedless(all, out removed));
        Assert.Equal(0, removed);
    }
}
