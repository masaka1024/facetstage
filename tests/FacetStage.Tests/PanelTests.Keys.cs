using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.MainFormTests;

namespace FacetStage.Tests;

/// <content>Copying keys, ranges, and what changes many keys at once: by the buttons below the timeline, the keys, the menu and the small windows.</content>
public sealed partial class PanelTests
{
    private static PanelCombo Target(MainForm form) => form.Side.Timeline.Buttons.Target;

    private static Button ButtonOf(MainForm form, Command command) =>
        form.Side.Timeline.Buttons.Controls.OfType<PanelButton>().Single(button => button.Text == Texts.NameOf(command));

    private static void PushBelow(PlayerWindow window, Command command) => Push(window, form => ButtonOf(form, command));

    private static void SetRange(PlayerWindow window, int from, int to) => window.Do(form =>
        (form.Side.Timeline.Buttons.FromBox.Value, form.Side.Timeline.Buttons.ToBox.Value) = (from, to));

    private static void PickRange(PlayerWindow window, string target)
    {
        Pick(window, Target, target);
        PushBelow(window, Command.SelectRange);
    }

    private static void GoTo(PlayerWindow window, int frame) => window.Do(form => form.Editor.GoTo(frame));

    private static void Key(PlayerWindow window, Keys key) => window.Press(form => form.Picture, key);

    private static string Notice(PlayerWindow window) => window.Get(form => form.Notice.Message);

    private static void Unselect(PlayerWindow window) => window.Do(form => form.Editor.Select(KeySelection.None));

    private static Func<NumbersQuestion, NumbersAnswer?> Typed(params decimal[] numbers) => question =>
    {
        Assert.Equal(question.Rows.Sum(row => row.Fields.Length), numbers.Length);
        return new(numbers, Array.ConvertAll(question.Marks, _ => true));
    };

    private static void Asked(PlayerWindow window, Command command, params decimal[] numbers)
    {
        window.Dialogs.Numbers = Typed(numbers);
        window.Run(command);
    }

    private static readonly (string File, string Target)[] RangesOfModel =
    [
        ("after", "全ﾌﾚｰﾑ"), ("after_2", "センター"), ("after_3", "表示･IK･外親"), ("after_4", "選択ﾎﾞｰﾝ"), ("after_5", "選択表情"), ("after_6", "全表情ﾌﾚｰﾑ"), ("after_7", "全ボーンﾌﾚｰﾑ"),
    ];

    /// <summary>What the user does in the window for each recording, and the file that has to come of it.</summary>
    private static readonly Dictionary<string, (string To, Action<PlayerWindow> Act)[]> KeyActs = new()
    {
        ["paste"] = [("after", w =>
        {
            Key(w, Keys.Control | Keys.C);
            Key(w, Keys.Control | Keys.V);
        })],
        ["paste_mirror"] = [("after", w =>
        {
            PushBelow(w, Command.Copy);
            PushBelow(w, Command.PasteMirrored);
        })],
        ["paste_other_frame"] = [("after", w =>
        {
            Unselect(w);
            ChooseKey(w, "首", 17);
            ChooseKey(w, "頭", 12, adds: true);
            PushBelow(w, Command.Copy);
            Choose(w, "上半身");
            Key(w, Keys.F);
        })],
        ["paste_model"] = [("after", w =>
        {
            PushBelow(w, Command.Copy);
            w.Run(Command.NextModel);
            PushBelow(w, Command.Paste);
            Assert.Equal("このモデルにないか、名前からは1つに決められない2個の行は、貼り付けませんでした。「右髪ＩＫ」「真面目」", Notice(w));
        })],
        ["scene_paste"] = [("after", w =>
        {
            w.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [.. AllTracks(d).Where(t => t.Kind >= TrackKind.Camera)], 9, 13, SelectMode.Only)));
            PushBelow(w, Command.Copy);
            w.Do(form => form.Editor.Select(d => d with { AccessoryPanel = d.AccessoryPanel with { Selected = 1 } }));
            PushBelow(w, Command.Paste);
        })],
        ["column_select"] = [("after", w => PushBelow(w, Command.SelectColumns))],
        ["range_model"] =
        [
            .. RangesOfModel.Select(step => (step.File, (Action<PlayerWindow>)(w =>
            {
                Unselect(w);
                SetRange(w, 10, 20);
                PickRange(w, step.Target);
            }))),
        ],
        ["range_camera"] =
        [
            ("after", w =>
            {
                SetRange(w, 30, 60);
                PickRange(w, "カメラ");
            }),
            ("after_3", w =>
            {
                PickRange(w, "照明");
                PickRange(w, "セルフ影");
            }),
            ("after_5", w => PickRange(w, "negi.x")), ("after_6", w => PickRange(w, "nekomimi.x")), ("after_7", w => PickRange(w, "重力")),
        ],
        ["columns"] =
        [
            ("after", w =>
            {
                foreach (var (frame, key) in new[] { (90, Keys.J), (80, Keys.K), (60, Keys.U), (40, Keys.I) })
                {
                    GoTo(w, frame);
                    Key(w, key);
                }
            }),
            ("after_2", w =>
            {
                GoTo(w, 0);
                Key(w, Keys.K);
            }),
        ],
        ["columns_camera"] =
        [
            ("after", w =>
            {
                GoTo(w, 80);
                Key(w, Keys.K);
                GoTo(w, 40);
                Key(w, Keys.I);
            }),
            ("after_2", w =>
            {
                GoTo(w, 80);
                Key(w, Keys.J);
                GoTo(w, 40);
                Key(w, Keys.U);
            }),
        ],
        ["scale_shrink"] = [("after", w =>
        {
            w.Dialogs.Numbers = Typed(10, 30, 0.75m);
            PushBelow(w, Command.ScaleRange);
        })],
        ["scale_grow"] = [("after", w => Asked(w, Command.ScaleRange, 10, 30, 1.35m))],
        ["remove_needless"] =
        [
            ("after", w =>
            {
                w.Run(Command.RemoveNeedlessKeys);
                Assert.Equal(["不要ポイントの削除6個のポイントを削除しました"], w.Dialogs.Said);
            }),
            ("after_2", w =>
            {
                w.Run(Command.SelectAllBones);
                w.Run(Command.RemoveNeedlessKeys);
                Assert.Equal("不要ポイントの削除0個のポイントを削除しました", w.Dialogs.Said[^1]);
            }),
        ],
        ["correct"] =
        [
            ("after", w =>
            {
                w.Dialogs.Numbers = Typed(1.5m, 0.1m, 2, 0.2m, -1, 0.3m, 0.5m, 10, 1.5m, 20, 2, 30);
                Key(w, Keys.R);
            }),
            ("after_2", w => Asked(w, Command.CorrectMorphKeys, 1.5m, 0.1m)),
        ],
        ["correct_camera"] = [("after", w => Asked(w, Command.CorrectCameraKeys, 1.5m, 0.1m, 2, 0.2m, -1, 0.3m, 0.5m, 10, 1.5m, 20, 2, 30, 2, 5, 1.5m, 3))],
        ["centre_bias"] = [("after", w =>
        {
            w.Dialogs.Numbers = Typed(1, 2, 3);
            Key(w, Keys.D);
        })],
    };

    public static TheoryData<string> KeyActNames => [.. KeyActs.Keys];

    [Theory]
    [MemberData(nameof(KeyActNames))]
    public void Keys_MatchMmd(string name)
    {
        var recording = EditRecordings.Get(name);
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write($"{name}.pmm", File.ReadAllBytes(recording.PathOf("before.pmm"))));
        foreach (var (to, act) in KeyActs[name])
        {
            act(window);
            var (expected, ours) = (recording.Project(to), Document(window));
            if (name == "range_camera")
            {
                // MMD writes what was chosen here over the choice of a model.
                expected = expected with { Settings = expected.Settings with { Ranges = ours.Settings.Ranges } };
            }

            EditRuleTests.Same(expected, KeyBatchRecordingTests.WithLastBitsOf(name, expected, ours), $"{name} {to}");
        }
    }

    /// <summary>With keys of the first bone at 0 and 9000, the first of them chosen.</summary>
    private PlayerWindow WithKey(out int last)
    {
        var window = Opened();
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], 0, 0, SelectMode.Only)));
        last = Document(window).Models[0].Bones[0][^1].Frame;
        return window;
    }

    private static int[] FramesOfFirst(PlayerWindow window) => [.. Document(window).Models[0].Bones[0].Select(k => k.Frame)];

    /// <summary>One step each, that says what it was. Without a chosen key the old copy stays, and the user hears it.</summary>
    [Fact]
    public void Copy_StaysUntilTheNext()
    {
        using var window = WithKey(out var last);
        Key(window, Keys.Control | Keys.V);
        Assert.Contains("コピーしたキーがありません", Notice(window));
        PushBelow(window, Command.Copy);
        Assert.Null(Steps(window).Undo);
        window.Do(form => form.Notice.Tell(""));
        Unselect(window);
        PushBelow(window, Command.Copy);
        Assert.Equal(Texts.NothingToCopy, Notice(window));

        GoTo(window, 40);
        PushBelow(window, Command.Paste);
        Assert.Equal([0, 40, last], FramesOfFirst(window));
        Assert.Equal((Texts.PastingKeys, null), (Steps(window).Undo, Steps(window).Redo));
        window.Run(Command.Undo);
        Assert.Equal([0, last], FramesOfFirst(window));
        Assert.Null(Steps(window).Undo);

        // Also in another project, as the bones have the same names.
        window.Open(ProjectPlayTests.Write(_folder, "b"));
        window.Do(form => form.Editor.Select(document => document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } }));
        GoTo(window, 50);
        PushBelow(window, Command.Paste);
        Assert.Contains(50, FramesOfFirst(window));
    }

    [Fact]
    public void Paste_BeyondTheLimit_IsSaid()
    {
        using var window = WithKey(out var last);
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], 0, last, SelectMode.Only)));
        PushBelow(window, Command.Copy);
        GoTo(window, KeyEdits.LastFrame);
        var before = Document(window);

        PushBelow(window, Command.Paste);

        Assert.Same(before, Document(window));
        Assert.Contains("600,000 より後になります", Notice(window));
        Assert.Null(Steps(window).Undo);
    }

    /// <summary>A damaged file, or one of another program, can say that a model is worked on though it has none.</summary>
    [Fact]
    public void Paste_WithoutAModel_IsSaid()
    {
        using var window = WithKey(out _);
        PushBelow(window, Command.Copy);
        OpenChanged(window, d => d with { Models = [], View = d.View with { IsEditingCamera = false }, Settings = d.Settings with { Ranges = [] } });
        Assert.False(Document(window).View.IsEditingCamera);

        Key(window, Keys.Control | Keys.V);

        Assert.Contains("モデルがありません", Notice(window));
        Assert.Null(Steps(window).Undo);
    }

    /// <summary>A key whose numbers were counted from a bone that is not here, and an accessory that is not.</summary>
    [Fact]
    public void Paste_InCameraMode_SaysWhatIsLost()
    {
        var recording = EditRecordings.Get("scene_paste");
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(recording.PathOf("before.pmm"))));
        var number = Document(window).Models[0].Number;
        window.Do(form => form.Editor.Do("x", d => d with { Camera = [.. d.Camera.Select(k => k.Frame is >= 9 and <= 13 ? k with { Follow = new PmmBoneRef(number, 0) } : k)] }));
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [.. AllTracks(d).Where(t => t.Kind >= TrackKind.Camera)], 9, 13, SelectMode.Only)));
        PushBelow(window, Command.Copy);
        OpenChanged(window, d => d with
        {
            Accessories = [d.Accessories[0]],
            Models = [d.Models[0] with { Name = "ほかの人形", File = @"UserFile\Model\other.pmd", Data = null }, .. d.Models.Skip(1)],
        });

        PushBelow(window, Command.Paste);

        Assert.Equal(
            "この作品にないか、名前からは1つに決められない1個のアクセサリのキーは、貼り付けませんでした。「nekomimi.x」\r\nキーが追っていたボーンや親が、この作品にありません。次の行のキーは、何も追わないものとして貼り付けたので、位置や向きがずれることがあります。「カメラ」", Notice(window));
    }

    /// <summary>The project of the window, written with something else in it and opened.</summary>
    private void OpenChanged(PlayerWindow window, Func<PmmDocument, PmmDocument> change)
    {
        var file = new MemoryStream();
        Formats.PmmWriter.Write(file, change(Document(window)));
        window.Open(_folder.Write("b.pmm", file.ToArray()));
    }

    /// <summary>A pose too goes only where the name is found, and the user hears of the rest.</summary>
    [Fact]
    public void Pose_SaysWhatIsMissing()
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(EditRecordings.Get("paste_model").PathOf("before.pmm"))));
        Choose(window, "右髪ＩＫ", "頭");
        window.Run(Command.CopyPose);
        window.Run(Command.PastePose);
        Assert.Equal("", Notice(window));
        window.Run(Command.NextModel);

        window.Run(Command.PastePose);

        Assert.Equal("このモデルにないか、名前からは1つに決められない1個のボーンのポーズは、貼り付けませんでした。「右髪ＩＫ」", Notice(window));
    }

    /// <summary>The numbers of the small windows are asked for as MMD has them, and with each of them there is one step; none when the user changes his mind, or typed what changes nothing.</summary>
    [Fact]
    public void SmallWindows_AskLikeMmd()
    {
        using var window = WithKey(out _);
        var before = Document(window);
        var asked = new List<NumbersQuestion>();
        window.Dialogs.Numbers = question =>
        {
            asked.Add(question);
            return null;
        };
        Command[] commands = [Command.ScaleRange, Command.CorrectBoneKeys, Command.AddCentreBias];
        Assert.All(commands, window.Run);
        Assert.Equal(["時間拡大(縮小)率", "ﾎﾞｰﾝﾌﾚｰﾑ位置角度補正", "バイアス付加"], asked.Select(q => q.Title));
        Assert.Equal(["フレーム", "倍率"], asked[0].Rows.Select(row => row.Name));
        Assert.Equal(["0", "0", "1.0"], asked[0].Rows.SelectMany(row => row.Fields).Select(field => $"{field.Start}"));
        Assert.Equal(["ボーン", "表情", "表示・IK・外観"], asked[0].Marks);
        Assert.Equal(["ボーン位置 X", "ボーン位置 Y", "ボーン位置 Z", "角度 X", "角度 Y", "角度 Z"], asked[1].Rows.Select(row => row.Name));
        Assert.All(asked[1].Rows, row => Assert.Equal(["×1.0", "＋0.0"], row.Fields.Select(field => $"{field.Mark}{field.Start}")));
        Assert.Equal(["X", "Y", "Z"], asked[2].Rows.Select(row => row.Name));
        Assert.Same(before, Document(window));
        Assert.Equal((null, ""), (Steps(window).Undo, Notice(window)));

        // As they are at first.
        window.Dialogs.Numbers = question => new([.. question.Rows.SelectMany(row => row.Fields).Select(field => field.Start)], Array.ConvertAll(question.Marks, _ => true));
        Assert.All(commands[1..], window.Run);
        Assert.Same(before, Document(window));
        Assert.Equal((null, ""), (Steps(window).Undo, Notice(window)));

        Asked(window, Command.CorrectBoneKeys, 1, 1, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0);
        Assert.Equal(Texts.CorrectingBones, Steps(window).Undo);
        window.Run(Command.Undo);

        // Without a key nobody is asked for numbers that mean nothing.
        Unselect(window);
        asked.Clear();
        Assert.All(new[] { Command.CorrectBoneKeys, Command.CorrectMorphKeys, Command.AddCentreBias }, command =>
        {
            window.Do(form => form.Notice.Tell(""));
            window.Run(command);
            Assert.Equal(Texts.NoKeyChosen, Notice(window));
        });
        Assert.Empty(asked);

        window.Run(Command.SwitchMode);
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Camera, 0, 0)], 0, 0, SelectMode.Only)));
        window.Dialogs.Numbers = question =>
        {
            asked.Add(question);
            return null;
        };
        window.Run(Command.CorrectCameraKeys);
        Assert.Equal(["カメラ中心 X", "カメラ中心 Y", "カメラ中心 Z", "角度 X", "角度 Y", "角度 Z", "距離", "視野角"], asked.Single().Rows.Select(row => row.Name));
    }

    /// <summary>While the numbers are asked for Windows brings something that changes what they were for.</summary>
    [Fact]
    public void SmallWindow_AnswerIsForWhatWasAsked()
    {
        using var window = WithKey(out var last);
        window.Dialogs.Numbers = _ =>
        {
            window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], last, last, SelectMode.Only)));
            return new([1, 5, 1, 5, 1, 5, 1, 0, 1, 0, 1, 0], []);
        };

        window.Run(Command.CorrectBoneKeys);

        Assert.Null(Steps(window).Undo);
        Assert.Contains("数を入れているあいだに", Notice(window));

        // Who changes his mind has nothing to be told.
        window.Do(form => form.Notice.Tell(""));
        window.Dialogs.Numbers = _ =>
        {
            Unselect(window);
            return null;
        };
        window.Run(Command.CorrectBoneKeys);
        Assert.Equal("", Notice(window));
    }

    [Fact]
    public void Range_IsChosen()
    {
        using var window = Opened();
        Assert.Equal((true, true, true, "選択ﾎﾞｰﾝ"), Parts());
        Assert.Equal(0, window.Get(form => form.Side.Timeline.Buttons.FromBox.Value));

        // The place is kept in the project for each model, and is no change to be saved.
        Pick(window, Target, "全ﾌﾚｰﾑ");
        var (number, title) = (Document(window).Models[0].Number, Title(window));
        Assert.Contains((number, 0), Document(window).Settings.Ranges!.Value);
        Assert.Equal((null, "a.pmm - FacetStage"), (Steps(window).Undo, title));

        // From the last to the first one too, and Enter in a box is enough for its number.
        window.Type(form => form.Side.Timeline.Buttons.FromBox, "9000");
        PushBelow(window, Command.SelectRange);
        Assert.All(Document(window).Models[0].Bones[0], key => Assert.True(key.IsSelected));

        // 選択表情 means the one that was chosen last by the user, and nothing before that.
        Unselect(window);
        PickRange(window, "選択表情");
        Assert.DoesNotContain(Document(window).Models[0].Morphs.SelectMany(keys => keys), key => key.IsSelected);
        Pick(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Names, RigModel.BoneMorph);
        PushBelow(window, Command.SelectRange);
        Assert.Contains(Document(window).Models[0].Morphs.SelectMany(keys => keys), key => key.IsSelected);

        // The camera has its own list, and does not change what was chosen for the model.
        window.Run(Command.SwitchMode);
        Assert.Equal((true, true, true, "カメラ"), Parts());
        Pick(window, Target, "照明");
        PushBelow(window, Command.SelectRange);
        Assert.Contains(Document(window).Light, key => key.IsSelected);
        window.Run(Command.SwitchMode);
        Assert.Equal((true, true, true, "選択表情"), Parts());
        window.Run(Command.SwitchMode);
        Assert.Equal((true, true, true, "照明"), Parts());

        Key(window, Keys.P);
        window.WaitUntil(form => form.Session.Playback!.IsPlaying);
        Assert.Equal((false, false, false, "照明"), Parts());

        (bool, bool, bool, string) Parts() => window.Get(form =>
        {
            var buttons = form.Side.Timeline.Buttons;
            return (buttons.Target.Enabled, buttons.FromBox.Enabled, buttons.ToBox.Enabled, buttons.Target.Text);
        });
    }

    /// <summary>Behind MMD's entries stand those of the bones that MMD does not show. Their numbers mean nothing to MMD, so the file gets the usual one, and the window keeps the choice.</summary>
    [Fact]
    public void Range_WhatMmdDoesNotHave_StaysInTheWindow()
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(EditRecordings.Get("range_model").PathOf("before.pmm"))));
        var targets = KeyRanges.Targets(Document(window));
        Assert.True(targets.Length > 103);
        Pick(window, Target, "上半身");
        Assert.Equal(29, InFile());

        Pick(window, Target, "左髪７");
        Assert.Equal((KeyRanges.UsualTarget, "左髪７"), (InFile(), Shown()));
        PushBelow(window, Command.SelectRange);
        Assert.Contains(Document(window).Models[0].Bones[EditRuleTests.NowOf(Document(window), "左髪７").Item], key => key.IsSelected);
        window.Run(Command.SwitchMode);
        window.Run(Command.SwitchMode);
        Assert.Equal((KeyRanges.UsualTarget, "左髪７"), (InFile(), Shown()));

        Pick(window, Target, "右足首");
        Assert.Equal((102, "右足首"), (InFile(), Shown()));

        // A number that MMD does not know, as another program could have written it, is none of ours.
        OpenChanged(window, d => d with { Settings = d.Settings with { Ranges = [.. d.Models.Select(m => (m.Number, 104))] } });
        Assert.Equal((104, "選択ﾎﾞｰﾝ"), (InFile(), Shown()));

        // It is not written along with another model's.
        window.Run(Command.NextModel);
        Pick(window, Target, "全ﾌﾚｰﾑ");
        Assert.Equal([(Document(window).Models[0].Number, KeyRanges.UsualTarget), (Document(window).Models[1].Number, 0)], Document(window).Settings.Ranges!.Value);

        int InFile() => Document(window).Settings.Ranges!.Value[0].Range;

        string Shown() => window.Get(form => Target(form).Text);
    }

    /// <summary>The row of an expression in the timeline counts as well as the list on its panel.</summary>
    [Fact]
    public void Range_MorphOfTheTimeline()
    {
        using var window = Opened();
        window.Do(form =>
        {
            var view = form.Side.Timeline.View;
            var row = view.Rows.FirstOrDefault(r => r.Name == RigModel.BoneMorph);
            if (row is null)
            {
                view.ClickRow(view.Rows.Single(r => r.IsGroup && r.Name == "表情"), isMark: true);
                row = view.Rows.Single(r => r.Name == RigModel.BoneMorph);
            }

            view.ClickRow(row, isMark: false);
        });
        Unselect(window);

        PickRange(window, "選択表情");

        Assert.Contains(Document(window).Models[0].Morphs.SelectMany(keys => keys), key => key.IsSelected);
    }

    /// <summary>What belongs to a model is grey for the camera, and the other way round; the rest is for both. While the film plays all of it is grey.</summary>
    [Fact]
    public void KeyCommands_AreGreyWhereTheyMeanNothing()
    {
        Command[] model =
        [
            Command.PasteMirrored, Command.PasteToFrame, Command.CorrectBoneKeys, Command.CorrectMorphKeys, Command.AddCentreBias, Command.SelectBoneKeys, Command.SelectMorphKeys, Command.SelectDisplayKeys,
        ];
        Command[] camera =
        [
            Command.CorrectCameraKeys, Command.SelectCameraKeys, Command.SelectLightKeys, Command.SelectSelfShadowKeys, Command.SelectGravityKeys, Command.SelectAccessoryKeys,
        ];
        Command[] both =
        [
            Command.Copy, Command.Paste, Command.SelectColumns, Command.SelectRange, Command.ScaleRange, Command.InsertFrame, Command.RemoveFrame, Command.InsertMorphFrame,
            Command.RemoveMorphFrame, Command.RemoveNeedlessKeys,
        ];
        using var window = Opened();
        Same([.. model, .. both]);
        window.Run(Command.SwitchMode);
        Same([.. camera, .. both]);
        Key(window, Keys.P);
        window.WaitUntil(form => form.Session.Playback!.IsPlaying);
        Same([]);

        void Same(Command[] expected) => Assert.Equal(expected.Order(), model.Concat(camera).Concat(both).Where(c => window.Get(form => form.Commands.CanRun(c))).Order());
    }

    /// <summary>すべて選択 of the menu: all keys of the kind, beside what is chosen already, and no step for undo.</summary>
    [Fact]
    public void SelectAll_ByTheMenu()
    {
        using var window = Opened();
        window.Run(Command.SelectBoneKeys);
        window.Run(Command.SelectMorphKeys);
        var model = Document(window).Models[0];
        Assert.All(model.Bones.SelectMany(keys => keys), key => Assert.True(key.IsSelected));
        Assert.All(model.Morphs.SelectMany(keys => keys), key => Assert.True(key.IsSelected));
        Assert.DoesNotContain(model.Display, key => key.IsSelected);
        window.Run(Command.SelectDisplayKeys);
        Assert.All(Document(window).Models[0].Display, key => Assert.True(key.IsSelected));
        window.Run(Command.SwitchMode);
        window.Run(Command.SelectLightKeys);
        Assert.All(Document(window).Light, key => Assert.True(key.IsSelected));
        Assert.DoesNotContain(Document(window).Camera, key => key.IsSelected);
        Assert.Null(Steps(window).Undo);
    }

    /// <summary>What cannot do anything says why, instead of being silent.</summary>
    [Fact]
    public void Batches_SayWhenNothingChanges()
    {
        using var window = WithKey(out var last);
        GoTo(window, last + 5);
        var before = Document(window);
        Key(window, Keys.I);
        Assert.Equal(Texts.NothingToMove, Notice(window));
        window.Do(form => form.Notice.Tell(""));
        Asked(window, Command.ScaleRange, 0, 0, 0.5m);
        Assert.Equal(Texts.NothingToScale, Notice(window));
        Assert.Same(before, Document(window));
        Assert.Null(Steps(window).Undo);

        GoTo(window, 1);
        Key(window, Keys.I);
        Assert.Equal([0, last + 1], FramesOfFirst(window));
        Assert.Equal(Texts.InsertingFrame, Steps(window).Undo);
    }

    /// <summary>The small window itself, which does not come onto the screen here.</summary>
    [Fact]
    public void NumbersForm_TakesOnlyWhatIsPossible()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                var frame = new NumberField("", 0, 0, 600_000, IsWhole: true);
                using var form = new NumbersForm(new("題", [new("フレーム", frame, frame with { Mark = "～" }), new("倍率", new NumberField("×", 1.0m, 0.0001m, 100))], "ボーン", "表情"));
                Assert.Equal(("題", "", true), (form.Text, form.Problem, form.CanAccept));
                Assert.Equal(["0", "0", "1.0"], form.Boxes.Select(box => box.Text));
                Assert.Equal(["フレーム", "フレーム ～", "倍率 ×"], form.Boxes.Select(box => box.AccessibleName));

                (form.Boxes[0].Text, form.Boxes[1].Text, form.Boxes[2].Text) = ("１０", " 30 ", "0.35");
                form.Marks[1].Checked = false;
                Assert.True(form.CanAccept);
                Assert.Equal([10, 30, 0.35m], form.Answer.Numbers);
                Assert.Equal([true, false], form.Answer.Marks);

                foreach (var (box, text) in new[] { (0, "1.5"), (0, "-1"), (1, "600001"), (1, "1,000"), (2, "0"), (2, ""), (2, "x") })
                {
                    var old = form.Boxes[box].Text;
                    form.Boxes[box].Text = text;
                    Assert.False(form.CanAccept, text);
                    Assert.Contains(form.Boxes[box].AccessibleName!, form.Problem);
                    form.Boxes[box].Text = old;
                    Assert.True(form.CanAccept);
                }

                form.Marks[0].Checked = false;
                Assert.Equal((false, Texts.NothingMarked), (form.CanAccept, form.Problem));

                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    form.Rescale(dpi);
                    var parts = form.Controls.Cast<Control>().ToArray();
                    Assert.All(parts, part => Assert.True(form.ClientRectangle.Contains(part.Bounds), $"{part.GetType().Name} {part.Text} {part.Bounds} in {form.ClientRectangle}"));
                    Assert.All(parts, part => Assert.DoesNotContain(parts, other => other != part && other.Bounds.IntersectsWith(part.Bounds)));
                }

                // One that has to be said by the user is empty at first, and refused until then.
                using var blank = new NumbersForm(new("題", [new("開始", frame with { IsBlank = true })]));
                Assert.Equal(("", false), (blank.Boxes[0].Text, blank.CanAccept));
                blank.Boxes[0].Text = "7";
                Assert.Equal([7], blank.Answer.Numbers);

                // A mark that says how something is, and not what is meant, can be off; and something can be told below.
                using var state = new NumbersForm(new("題", [new("量", new NumberField("", 1))], "印", "印2") { AreOn = [false, true], NeedsMark = false, Note = new string('あ', 80), Accept = "登録" });
                Assert.Equal([false, true], state.Marks.Select(mark => mark.Checked));
                state.Marks[1].Checked = false;
                Assert.True(state.CanAccept);
                Assert.Contains(state.Controls.OfType<Button>(), button => button.Text == "登録");
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    state.Rescale(dpi);
                    var note = state.Controls.OfType<Label>().Single(label => label.Text.StartsWith('あ'));
                    Assert.True(note.Height >= 2 * state.Font.Height && state.ClientRectangle.Contains(note.Bounds));
                    Assert.DoesNotContain(state.Controls.Cast<Control>(), other => other != note && other.Bounds.IntersectsWith(note.Bounds));
                }
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }
}
