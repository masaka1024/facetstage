using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>Whether the edits do what MMD did in the recordings, and by name what they do otherwise on purpose.</summary>
public sealed class EditRuleTests
{
    /// <summary>Those that the recordings of undoing touch.</summary>
    private static readonly string[] Expressions = ["真面目", "まばたき", "あ", "う"];

    private static readonly RegisterOptions BothButtons = new(SetsCurves: true, WithPhysics: true);
    private static readonly TrackRef Camera = new(TrackKind.Camera, 0, 0), Light = new(TrackKind.Light, 0, 0), SelfShadow = new(TrackKind.SelfShadow, 0, 0),
        Gravity = new(TrackKind.Gravity, 0, 0);

    /// <summary>
    /// For each recording that asks for something the core can do: the same done here, with the name of the project that MMD saved then. Values that MMD's
    /// panels were given and that no instructions name are taken from that project.
    /// </summary>
    private static readonly Dictionary<string, Func<EditRecording, IEnumerable<(string File, PmmDocument Ours)>>> Operations = new()
    {
        ["register_auto_on"] = r => [("after", Register(Opened(r.Before), BothButtons, SelectedBones(r.Before)))],
        // Linear curves or those of the replaced key, and 物理オフ for 左髪１ alone, on its key and as shown.
        ["register_auto_off"] = r => [("after", Register(Opened(r.Before), new RegisterOptions(SetsCurves: false, WithPhysics: false), SelectedBones(r.Before)))],
        // One expression and then the display. What was changed without a key stays, unlike after deleting.
        ["register_morph_display"] = r => [("after", Register(Register(Opened(r.Before), Morph(r.Before, "あ")), Display(r.Before)))],
        ["register_all_morphs"] = AllMorphs,
        ["pose_numbers"] = Numbers,
        ["pose_mirror"] = r => [("after", PoseEdits.Mirror(Opened(r.Before), 0, [.. SelectedBones(r.Before).Select(t => t.Item)]))],
        ["delete"] = r => [("after", KeyEdits.Delete(Opened(r.Before)))],
        ["scene_delete"] = r => [("after", KeyEdits.Delete(Opened(r.Before)))],
        // 下半身: 10 goes to 17, but 17 only to 19, as 20 is not selected.
        ["move_onto"] = r => [("after", KeyEdits.Move(SelectOnly(Opened(r.Before), "下半身", 10, 17), 7))],
        // 下半身: 17, 20 and 24 go to 5, 8 and 12, but 10 only to 1.
        ["move_left"] = r => [("after", KeyEdits.Move(SelectOnly(Opened(r.Before), "下半身", 10, 17, 20, 24), -12))],
        ["camera_register"] = r => [("after", Register(WithCamera(Opened(r.Before), r.After), Camera))],
        // Following 頭 since a moment ago, with zeros in all fields.
        ["camera_follow"] = r => [("after_2", Register(r.After, Camera))],
        ["light_shadow_gravity"] = Stage,
        ["scene_enter"] = r => [("after", Register(Opened(r.Before), Light)), ("after_2", Register(r.After, Gravity))],
        ["accessory_register"] = Accessory,
        ["parent_keep"] = r => [("after", KeepParent(r, "before", "after")), ("after_2", KeepParent(r, "after_undo", "after_2"))],
        ["parent_none"] = NoParent,
        ["undo_steps"] = r => [.. Steps(r).Take(3)],
    };

    public static TheoryData<string> Names => [.. Operations.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Edits_MatchMmd(string name)
    {
        var recording = EditRecordings.Get(name);
        foreach (var (file, ours) in Operations[name](recording))
        {
            Same(recording.Project(file), ours, file);
        }
    }

    /// <summary>
    /// The key of 左足ＩＫ at 0 was dragged to 7, and stayed. MMD has lost what was changed without a key all the same (編集の働き.md, chapter 11).
    /// </summary>
    [Fact]
    public void Move_OfNothing_KeepsWhatMmdLoses()
    {
        var recording = EditRecordings.Get("move_onto");

        var (before, expected) = (SelectOnly(recording.Project("after_undo"), "左足ＩＫ", 0), recording.Project("after_2"));
        var after = KeyEdits.Move(before, 7);

        Assert.Same(before, after);
        Same(WithModel(expected, 0, m => m with { Now = after.Models[0].Now }), after);
        Assert.NotEqual(NowOf(expected, "センター").Now.Move, NowOf(after, "センター").Now.Move);
    }

    /// <summary>
    /// MMD's 元に戻す brings back the keys and the values of bones alone (編集の働き.md, chapter 7), and not always the curve of the key behind. Here it brings back
    /// everything. The kinds that MMD left as they were after the edit are named.
    /// </summary>
    [Theory]
    [InlineData("delete", "曲線, 表情のキー, 表示のキー, 表情の値, 表示の値")]
    [InlineData("move_onto", "表情の値, 表示の値")]
    [InlineData("register_morph_display", "選択, 表情のキー, 表示のキー")]
    [InlineData("parent_keep", "曲線, 表示のキー, 表示の値")]
    public void Undo_BringsBackMoreThanMmd(string name, string leftByMmd)
    {
        var recording = EditRecordings.Get(name);
        var before = Opened(recording.Before);
        before = name == "move_onto" ? SelectOnly(before, "下半身", 10, 17) : before;
        var session = new EditSession(before);
        session.Do(name, _ => Operations[name](recording).First().Ours);

        Assert.True(session.Undo());

        Assert.Same(before, session.Document);
        Assert.Equal(leftByMmd, Kinds(Differences(recording.Project("after_undo"), before)));
    }

    /// <summary>
    /// undo_steps, after_4: MMD goes back to frame 40 and gives the bones their values without a key again, as here. But it leaves the expressions of frame 41,
    /// the selection and the other model. 首 registered before that is one more step in both. MMD's やり直し then stays at 40 and shows the keys; here it goes to 41 again.
    /// </summary>
    [Fact]
    public void Undo_OfGoing_BringsBackMoreThanMmd()
    {
        var recording = EditRecordings.Get("undo_steps");
        var steps = Steps(recording).ToArray();

        var (mmd, ours) = (recording.Project("after_4"), steps[3].Ours);
        // The other model goes back here, and stays as at 41 in MMD.
        Assert.Equal(recording.Project("after_3").Models[1].Now.Bones, mmd.Models[1].Now.Bones);
        Assert.NotEqual(ours.Models[1].Now.Bones, mmd.Models[1].Now.Bones);
        mmd = WithModel(mmd, 1, m => m with { Now = ours.Models[1].Now });
        Assert.Equal("選択, 表情の値, 表示の値", Kinds(Differences(mmd, ours)));
        Same(recording.Project("after_3"), steps[4].Ours);
        Assert.Equal((40, 41), (recording.Project("after_redo").Settings.CurrentFrame, steps[4].Ours.Settings.CurrentFrame));
    }

    /// <summary>In MMD choosing another bone is a step of 元に戻す (undo_steps). Here it is none, as nothing of the work changes.</summary>
    [Fact]
    public void Selecting_IsNoStepUnlikeInMmd()
    {
        var session = new EditSession(Small());

        session.Select(d => d.Select(Head, 10));

        Assert.False(session.Undo());
        Assert.False(session.IsChanged);
    }

    /// <summary>The keys are MMD's; the values of now have to be those that it gave them.</summary>
    [Fact]
    public void Parents_AreAsInMmd()
    {
        foreach (var name in new[] { "parent_none", "parent_keep" })
        {
            var expected = EditRecordings.Get(name).After;
            var after = new NowValues(expected).At(expected.Settings.CurrentFrame);
            Assert.Equal(expected.Models.Select(m => string.Join(" ", m.Now.Parents)), after.Models.Select(m => string.Join(" ", m.Now.Parents)));
        }
    }

    /// <summary>In camera mode MMD has shown the frame anew before it saved.</summary>
    [Fact]
    public void CameraAndAccessories_AreAsInMmd()
    {
        var expected = EditRecordings.Get("orders").After;

        Same(expected, new NowValues(expected).At(expected.Settings.CurrentFrame));
    }

    /// <summary>全ての表情フレーム登録, which also shows the bones and the display as the motion has them, and 全ての表情リセット.</summary>
    private static IEnumerable<(string, PmmDocument)> AllMorphs(EditRecording recording)
    {
        var (before, place) = (Opened(recording.Before), recording.Before.View.SelectedModel);
        yield return ("after", MorphEdits.RegisterAll(before, place, BothButtons));
        yield return ("after_2", MorphEdits.Reset(recording.After, place));
    }

    /// <summary>The numbers typed for センター, which alone was selected.</summary>
    private static IEnumerable<(string, PmmDocument)> Numbers(EditRecording recording)
    {
        var before = SelectBone(Opened(recording.Before), "センター");
        yield return ("after", PoseEdits.SetBone(before, 0, NowOf(before, "センター").Item, new Vector3(1.25f, -2.5f, 3.75f), BoneAngles.Turn(new Vector3(20, 30, 40))));
        yield return ("after_2", KeySelection.Unregistered(recording.After, 0));
    }

    private static IEnumerable<(string, PmmDocument)> Stage(EditRecording recording)
    {
        var first = recording.After;
        var before = Opened(recording.Before);
        // What was typed, as the instructions have it.
        before = Register(SceneEdits.SetLight(before, new PmmLightNow(new Vector3(101, 151, 201) / 256, new Vector3(0.2f, -0.7f, -0.4f))), Light);
        yield return ("after", Register(SceneEdits.SetSelfShadow(before, 2, SceneEdits.ShadowDistance(7000)), SelfShadow));
        yield return ("after_2", Register(SceneEdits.SetGravity(first, new PmmGravityNow(5.5f, 12, new Vector3(0.3f, -0.8f, 0.1f), true)), Gravity));
    }

    private static IEnumerable<(string, PmmDocument)> Accessory(EditRecording recording)
    {
        var (before, now) = (recording.Project("after_2"), recording.Project("after_3").Accessories[0].Now);
        yield return ("after_3", Register(before with { Accessories = before.Accessories.SetItem(0, before.Accessories[0] with { Now = now }) }, new TrackRef(TrackKind.Accessory, 0, 0)));
    }

    /// <summary>外親登録 for センター and then 登録 for it.</summary>
    private static PmmDocument KeepParent(EditRecording recording, string from, string to)
    {
        var (before, after) = (Opened(recording.Project(from)), recording.Project(to));
        var place = before.View.SelectedModel;
        var (item, now) = NowOf(after, "センター");
        before = Register(WithParents(before, after.Models[place].Now.Parents.Select(p => p.Parent)), Display(before));
        return Register(PoseEdits.SetBone(before, place, item, now.Move, now.Turn), Bone(before, "センター"));
    }

    /// <summary>左足ＩＫ on nothing and 右足ＩＫ on the ground, each with 外親登録 and フレーム登録, and then the root on 右手首 with 外親登録 only.</summary>
    private static IEnumerable<(string, PmmDocument)> NoParent(EditRecording recording)
    {
        var (document, after) = (Opened(recording.Before), recording.After);
        var place = document.View.SelectedModel;
        var parents = after.Models[place].Now.Parents;
        foreach (var name in new[] { "左足ＩＫ", "右足ＩＫ" })
        {
            var (item, now) = NowOf(after, name);
            var at = document.Models[place].ParentableBones.IndexOf(item);
            document = Register(WithParents(document, document.Models[place].Now.Parents.Select((p, i) => i == at ? parents[i].Parent : p.Parent)), Display(document));
            // フレーム登録 also selects the bone, while the panel goes on naming the other.
            var panel = document.Models[place].Panel;
            document = WithModel(SelectBone(document, name), place, m => m with { Panel = panel });
            document = Register(PoseEdits.SetBone(document, place, item, now.Move, now.Turn), Bone(document, name));
        }

        yield return ("after", Register(WithParents(document, parents.Select(p => p.Parent)), Display(document)));
    }

    /// <summary>首 registered, on to 41, 頭@12 deleted, 首 turned; three times undone, and one of them done again.</summary>
    private static IEnumerable<(string File, PmmDocument Ours)> Steps(EditRecording recording)
    {
        var before = SelectBone(Opened(recording.Before), "首");
        var (item, now) = NowOf(recording.After, "首");
        var session = new EditSession(before);
        session.Do("登録", d => Register(d, Bone(d, "首")));
        session.GoTo(41);
        session.Select(d => SelectOnly(d, "頭", 12));
        session.Do("削除", d => KeyEdits.Delete(d));
        session.Do("回す", d => PoseEdits.SetBone(d, 0, item, now.Move, now.Turn));
        yield return ("after", session.Document);
        foreach (var file in new[] { "after_2", "after_3", "after_4" })
        {
            Assert.True(session.Undo());
            yield return (file, session.Document);
        }

        Assert.True(session.Redo());
        yield return ("after_redo", session.Document);
    }

    private static PmmDocument Register(PmmDocument document, params TrackRef[] tracks) => Register(document, BothButtons, tracks);

    private static PmmDocument Register(PmmDocument document, RegisterOptions options, params TrackRef[] tracks) =>
        KeyEdits.Register(document, tracks, document.Settings.CurrentFrame, options);

    /// <summary>MMD does not use the light and the range of the self shadow that a file has as those of now, but those of the frame (control_stage).</summary>
    internal static PmmDocument Opened(PmmDocument document) => new NowValues(document).WhenOpened();

    private static PmmDocument WithCamera(PmmDocument document, PmmDocument other) =>
        document with { CameraNow = other.CameraNow, View = document.View with { ViewAngle = other.View.ViewAngle } };

    private static PmmDocument WithParents(PmmDocument document, IEnumerable<PmmBoneRef> parents) => WithModel(document, document.View.SelectedModel,
        m => m with { Now = m.Now with { Parents = [.. m.Now.Parents.Zip(parents, (old, parent) => old.Parent == parent ? old : old with { Parent = parent })] } });

    private static TrackRef Display(PmmDocument document) => new(TrackKind.Display, document.View.SelectedModel, 0);

    private static TrackRef Bone(PmmDocument document, string name) => new(TrackKind.Bone, document.View.SelectedModel, NowOf(document, name).Item);

    private static TrackRef Morph(PmmDocument document, string name) =>
        new(TrackKind.Morph, document.View.SelectedModel, document.Models[document.View.SelectedModel].MorphNames.Index().Single(m => m.Item.Text == name).Index);

    internal static (int Item, PmmBoneNow Now) NowOf(PmmDocument document, string bone)
    {
        var model = document.Models[document.View.SelectedModel];
        var item = model.BoneNames.Index().Single(b => b.Item.Text == bone).Index;
        return (item, model.Now.Bones[item]);
    }

    private static TrackRef[] SelectedBones(PmmDocument document)
    {
        var place = document.View.SelectedModel;
        return [.. document.Models[place].Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => new TrackRef(TrackKind.Bone, place, b.Index))];
    }

    /// <summary>A click on the name of a bone.</summary>
    internal static PmmDocument SelectBone(PmmDocument document, string bone)
    {
        var item = NowOf(document, bone).Item;
        return WithModel(document, document.View.SelectedModel, m => m with
        {
            Now = m.Now with { Bones = [.. m.Now.Bones.Select((b, i) => b with { IsSelected = i == item })] },
            Panel = m.Panel with { SelectedBone = item },
        });
    }

    /// <summary>How far the scroll bar of the timeline goes is written anew by what sets, loads, moves and scales keys, and in camera mode by what pastes them or moves columns, too.</summary>
    [Theory]
    [InlineData("register_auto_on", 91)] // at 40: the last frame of the model
    [InlineData("camera_register", 40)] // at 40: the last key that was set, though there are some at 81
    [InlineData("move_onto", 91)]
    [InlineData("scale_grow", 157)]
    [InlineData("scale_shrink", 150)] // The last key is at 145 now, but the last frame of the model stays.
    [InlineData("vmd_load", 25)]
    [InlineData("camera_vmd", 100)]
    [InlineData("vmd_ik", 20)]
    [InlineData("vmd_across", 30)]
    [InlineData("scene_paste", 42)] // The last key that was pasted.
    [InlineData("columns_camera", 81)] // The last key that came to another frame.
    [InlineData("paste", 0)] // Of a model.
    [InlineData("columns", 0)]
    [InlineData("correct", 0)]
    [InlineData("delete", 0)]
    [InlineData("centre_bias", 0)]
    public void Reach_OfTheTimeline_MatchesMmd(string name, int reach)
    {
        var recording = name is "vmd_ik" or "vmd_across" ? EditRecordings.More(name) : EditRecordings.Get(name);
        var before = recording.Before;
        PmmDocument Load(string motion, int frame) => MotionFiles.LoadMotion(before, before.View.SelectedModel, recording.Motion(motion), frame, []);
        var after = name switch
        {
            "register_auto_on" => KeyEdits.Register(before, [new(TrackKind.Bone, 0, 0)], 40, new RegisterOptions(true, true)),
            "camera_register" => KeyEdits.Register(before, [new(TrackKind.Camera, 0, 0)], 40, new RegisterOptions(true, true)),
            "move_onto" => KeyEdits.Move(SelectOnly(before, "下半身", 10, 17), 7),
            "scale_grow" => KeyBatches.Scale(before, 10, 30, 1.35m),
            "scale_shrink" => KeyBatches.Scale(before, 10, 30, 0.75m),
            "vmd_load" => Load("別のモデルの動き.vmd", 10),
            "camera_vmd" => MotionFiles.LoadCamera(before, recording.Motion("保存した物.vmd"), 100),
            "vmd_ik" => Load("vmd_ik.vmd", 10),
            "vmd_across" => Load("vmd_across.vmd", 0),
            "scene_paste" or "columns_camera" or "paste" or "columns" => KeyBatchRecordingTests.First(name, recording),
            "correct" => KeyCorrections.Correct(SelectOnly(before, "下半身", 10, 17), new Vector3(2), default, Vector3.One, default),
            "delete" => KeyEdits.Delete(SelectOnly(before, "下半身", 10, 17)),
            _ => KeyCorrections.AddCentreBias(SelectOnly(before, "センター", 0, 10), Vector3.One),
        };
        Assert.NotSame(before, after);
        Assert.Equal((0, reach), (before.Settings.TimelineState[1], recording.After.Settings.TimelineState[1]));
        Assert.Equal(reach, after.Settings.TimelineState[1]);
        Assert.Equal(before.Settings.TimelineState.SetItem(1, reach), after.Settings.TimelineState);
    }

    /// <summary>A damaged file can say that a model is worked on which is not there. Then there are no keys to edit, but what belongs to no model can still be registered.</summary>
    [Theory]
    [InlineData(9, 2)]
    [InlineData(0, 0)]
    public void SelectedModel_ThatIsNotThere_StopsNothing(int selected, int models)
    {
        var document = EditRecordings.Get("light_shadow_gravity").Before;
        document = document with { Models = document.Models[..models], View = document.View with { IsEditingCamera = false, SelectedModel = selected } };
        foreach (var kind in new[] { TrackKind.Camera, TrackKind.Light, TrackKind.SelfShadow, TrackKind.Gravity, TrackKind.Accessory })
        {
            foreach (var frame in new[] { 40, 45 })
            {
                var after = KeyEdits.Register(document, [new(kind, 0, 0)], frame, new RegisterOptions(true, true));
                Assert.NotSame(document, after);
                Assert.Equal(frame, after.Settings.TimelineState[1]);
            }
        }

        Assert.Same(document, KeyEdits.Move(document, 3));
        Assert.Same(document, KeyEdits.Delete(document));
        Assert.Same(document, KeyBatches.Scale(document, 0, 30, 2));
        Assert.Same(document, KeyBatches.InsertFrame(document, 0, KeyParts.All));
        Assert.Same(document, KeyBatches.RemoveFrame(document, 10, KeyParts.All));
        Assert.Same(document, KeyBatches.RemoveNeedless(document, out _));
        Assert.Same(document, KeyCorrections.Correct(document, new Vector3(2), default, Vector3.One, default));
        Assert.Same(document, KeyCorrections.CorrectMorphs(document, 2, 0));
        Assert.Contains(TimelineRows.Of(document), row => row.Tracks is [{ Kind: TrackKind.Camera }]);
    }

    /// <summary>As someone does it in the timeline before an edit: just these keys, and none of the model's others.</summary>
    internal static PmmDocument SelectOnly(PmmDocument document, string bone, params int[] frames)
    {
        var place = document.View.SelectedModel;
        document = AllTracks(document).Where(t => t.Kind <= TrackKind.Display && t.Owner == place).Aggregate(document, (d, track) => d.Select(track));
        return document.Select(Bone(document, bone), frames);
    }

    internal static void Same(PmmDocument expected, PmmDocument actual, string what = "")
    {
        var differences = Differences(expected, actual).ToArray();
        Assert.True(differences.Length == 0, $"{what}{Environment.NewLine}{string.Join(Environment.NewLine, differences.Take(40))}");
    }

    internal static IEnumerable<string> Differences(PmmDocument expected, PmmDocument actual)
    {
        // What the timeline looks like is not the work of an edit: MMD writes it anew, and it was made wider for some recordings.
        expected = expected with
        {
            Settings = expected.Settings with { TimelineState = actual.Settings.TimelineState },
            View = expected.View with { TimelineWidth = actual.View.TimelineWidth },
        };
        // The last bits of a turn between two keys are not MMD's.
        foreach (var (model, own) in expected.Models.Zip(actual.Models))
        {
            Assert.All(model.Now.Bones.Zip(own.Now.Bones), b => Assert.InRange((b.First.Turn - b.Second.Turn).Length(), 0, 1e-6f));
        }

        return PmmCompare.Differences(expected, actual).Where(d => !d.EndsWith("今の値 回転", StringComparison.Ordinal));
    }

    /// <summary>Each kind once; a difference as it is when it is of none that MMD is known to leave.</summary>
    private static string Kinds(IEnumerable<string> differences) => string.Join(", ", differences.Select(d => d switch
    {
        _ when d.EndsWith(" 選択", StringComparison.Ordinal) => "選択",
        _ when d.EndsWith(" 補間曲線", StringComparison.Ordinal) => "曲線",
        _ when d.EndsWith("今の値 量", StringComparison.Ordinal) => "表情の値",
        _ when d.EndsWith("今の値 IK", StringComparison.Ordinal) || d.EndsWith("今の値 外部親", StringComparison.Ordinal) => "表示の値",
        _ when d.Contains(" 表示とIK ") => "表示のキー",
        _ when Expressions.Any(e => d.Contains($" {e} フレーム")) => "表情のキー",
        _ => d,
    }).Distinct());
}
