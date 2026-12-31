using System.Collections.Immutable;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.MainFormTests;

namespace FacetStage.Tests;

/// <content>Entering values, all keys of one kind of expression, and the keys of the bones that physics moves: what was recorded in the folder reference_more of testdata.</content>
public sealed partial class PanelTests
{
    /// <summary>Of commands that say something first, or have a window: what was asked for.</summary>
    private static NumbersQuestion AskedFor(PlayerWindow window, Command command, params decimal[] numbers)
    {
        NumbersQuestion? asked = null;
        window.Dialogs.Numbers = question =>
        {
            asked = question;
            return Typed(numbers)(question);
        };
        window.Run(command);
        return asked!;
    }

    private static string[] Starts(NumbersQuestion question) => [.. question.Rows.Select(row => $"{row.Name} {row.Fields.Single().Start}")];

    private static void Convert(PlayerWindow window, bool isOff)
    {
        window.Dialogs.Numbers = question =>
        {
            Assert.Equal("物理ON/OFFフレーム変換", question.Title);
            Assert.Equal(["ON (X印)", "OFF"], question.Choice!.Items);
            return new([], []) { Choice = isOff ? 1 : 0 };
        };
        window.Run(Command.ConvertPhysicsKeys);
    }

    /// <summary>What the user does for each file that MMD saved.</summary>
    private static readonly Dictionary<string, (string To, Action<PlayerWindow> Act)[]> MoreActs = new()
    {
        ["enter_values"] = [("after", w =>
        {
            var question = AskedFor(w, Command.EnterValues, 3.25m, -1.5m, 0.5m, 10, 20, 30);
            Assert.Equal("数値入力(ボーン)", question.Title);
            Assert.Equal(["位置 X 1.500", "位置 Y -0.750", "位置 Z 2.250", "角度(°) X軸 0.000", "角度(°) Y軸 -21.000", "角度(°) Z軸 0.000"], Starts(question));
        }), ("after_undo", w => w.Run(Command.Undo))],
        ["enter_values_camera"] = [("after", w =>
        {
            var question = AskedFor(w, Command.EnterValues, 1.25m, 9.5m, 0.75m, 10, 20, 30, 40);
            Assert.Equal("数値入力(カメラ)", question.Title);
            Assert.Equal(["位置 X 3.500", "位置 Y 11.000", "位置 Z -2.000", "角度(°) X軸 -12.000", "角度(°) Y軸 -25.000", "角度(°) Z軸 5.000", "距離 52.000"], Starts(question));
        })],
        ["zero_angles"] = [("after", w => w.Run(Command.ZeroAngles)), ("after_undo", w => w.Run(Command.Undo))],
        ["zero_angles_camera"] = [("after", w => w.Run(Command.ZeroAngles))],
        ["morph_remove"] = [("after", w => Remove(w, Command.RemoveLipKeys, "リップ")), ("after_2", w => Remove(w, Command.RemoveEyeKeys, "目")), ("after_3", w => Remove(w, Command.RemoveBrowKeys, "まゆ"))],
        ["physics_keys"] =
        [
            ("after", w => w.Run(Command.SelectPhysicsBones)), ("after_2", w => w.Run(Command.SelectPhysicsKeys)), ("after_3", w => Convert(w, isOff: true)),
            ("after_4", w =>
            {
                w.Run(Command.SelectBoneKeys);
                Convert(w, isOff: false);
            }),
        ],
    };

    private static void Remove(PlayerWindow window, Command command, string kind)
    {
        window.Dialogs.Yes = true;
        window.Dialogs.Said.Clear();
        window.Run(command);
        Assert.StartsWith($"{kind}のフレームを全て削除します", window.Dialogs.Said.Single());
    }

    public static TheoryData<string> MoreActNames => [.. MoreActs.Keys];

    /// <summary>Each time it is saved, and what stands in the file is compared with what MMD saved there.</summary>
    [Theory]
    [MemberData(nameof(MoreActNames))]
    public void Values_MatchMmd(string name)
    {
        var recording = EditRecordings.More(name);
        var file = _folder.Write($"{name}.pmm", File.ReadAllBytes(recording.PathOf("before.pmm")));
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(file);
        Assert.All(Document(window).Models, model => Assert.NotNull(model.Data));
        foreach (var (to, act) in MoreActs[name])
        {
            act(window);
            window.Run(Command.Save);
            var ours = PmmFiles.Read(File.ReadAllBytes(file));
            EditRuleTests.Same(ButForWhatIsKnown(name, recording.Project(to), recording.Before, ours), ours, $"{name} {to}");
        }

        // All of it can be undone, one step for each.
        var steps = 0;
        for (; Steps(window).Undo is not null; steps++)
        {
            window.Run(Command.Undo);
        }

        Assert.Equal(name switch { "morph_remove" => 3, "physics_keys" => 2, "enter_values" or "zero_angles" => 0, _ => 1 }, steps);
        if (name != "physics_keys")
        {
            window.Run(Command.Save);
            var ours = PmmFiles.Read(File.ReadAllBytes(file));
            EditRuleTests.Same(EditRuleTests.Opened(recording.Before), ours, $"{name} back");
        }
    }

    /// <summary>What is different on purpose, or was no work of the command.</summary>
    private static PmmDocument ButForWhatIsKnown(string name, PmmDocument expected, PmmDocument before, PmmDocument ours) => name switch
    {
        // Somebody turned the wheel in MMD between the two: it is how the model was looked at.
        "morph_remove" => expected with { CameraNow = before.CameraNow },

        // The last bits: MMD makes radians with 3.141595 in this window and with 3.141592 in its boxes (camera_register). Here it is the latter for both.
        "enter_values_camera" => (expected.CameraNow.Angle - ours.CameraNow.Angle).Length() < 1e-6f ? expected with { CameraNow = expected.CameraNow with { Angle = ours.CameraNow.Angle } } : expected,
        _ => expected,
    };

    /// <summary>What is changed without a key beside the camera stays, and the numbers that nobody types over stay to the last bit.</summary>
    [Fact]
    public void Camera_Values_LeaveTheRest()
    {
        using var window = Opened();
        window.Run(Command.SwitchMode);
        var light = new PmmLightNow(new Vector3(0.1f, 0.2f, 0.3f), Vector3.UnitX);
        window.Do(form => form.Editor.Do("x", d => SceneEdits.SetSelfShadow(SceneEdits.ChangeCamera(SceneEdits.SetLight(d, light), now => now with
        {
            Position = new Vector3(1.00049f, 2, 3), Angle = new Vector3(0.123456f, 0.234567f, 0.345678f),
        }), 2, 0.0421f)));
        var before = Document(window);

        window.Dialogs.Numbers = question => new([.. question.Rows.Select((row, i) => i == 1 ? 9 : row.Fields[0].Start)], []);
        window.Run(Command.EnterValues);
        Assert.Equal(before with { CameraNow = before.CameraNow with { Position = new Vector3(1.00049f, 9, 3) } }, Document(window));
        Assert.Equal(Texts.EnteringNumbers, Steps(window).Undo);
        window.Run(Command.ZeroAngles);
        Assert.Equal(before.CameraNow with { Position = new Vector3(1.00049f, 9, 3), Angle = default }, Document(window).CameraNow);
        Assert.Equal((light, 0.0421f), (Document(window).LightNow, Document(window).Settings.SelfShadowDistance));
        Assert.Equal(Texts.ZeroingAngles, Steps(window).Undo);
        window.Run(Command.Undo);
        window.Run(Command.Undo);
        Assert.Same(before, Document(window));
        window.Run(Command.Redo);
        window.Run(Command.Redo);
        Assert.Equal(Vector3.Zero, Document(window).CameraNow.Angle);
        Assert.Equal((light, 0.0421f), (Document(window).LightNow, Document(window).Settings.SelfShadowDistance));
        window.Run(Command.Undo);
        window.Run(Command.Undo);

        // As it was, or not at all: neither is a step.
        window.Run(Command.Undo);
        var undo = Steps(window).Undo;
        window.Dialogs.Numbers = question => new([.. question.Rows.Select(row => row.Fields[0].Start)], []);
        window.Run(Command.EnterValues);
        window.Dialogs.Numbers = _ => null;
        window.Run(Command.EnterValues);
        Assert.Equal((undo, ""), (Steps(window).Undo, Notice(window)));

        // Beside a bone the distance is Z of the place.
        window.Do(form => form.Editor.Do("x", d => SceneEdits.Follow(d, new PmmBoneRef(d.Models[0].Number, 0), default)));
        window.Dialogs.Numbers = question =>
        {
            Assert.Equal(6, question.Rows.Length);
            return new([1, 2, -30, 0, 0, 0], []);
        };
        window.Run(Command.EnterValues);
        Assert.Equal((new Vector3(1, 2, -30), new Vector3(1, 2, -30)), (Document(window).CameraNow.Position, Document(window).CameraNow.Eye));
    }

    /// <summary>What the bone cannot do is not asked for, and stays.</summary>
    [Fact]
    public void Bone_Values_AreThoseItHas()
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(EditRecordings.Get("range_model").PathOf("before.pmm"))));
        Choose(window, "頭");
        var before = EditRuleTests.NowOf(Document(window), "頭").Now;
        var question = AskedFor(window, Command.EnterValues, 10, 20, 30);
        Assert.Equal(["角度(°) X軸", "角度(°) Y軸", "角度(°) Z軸"], question.Rows.Select(row => row.Name));
        var now = EditRuleTests.NowOf(Document(window), "頭").Now;
        Assert.Equal((before.Move, BoneAngles.Turn(new Vector3(10, 20, 30)), true), (now.Move, now.Turn, now.IsEdited));

        // It keeps to its axis, as with the boxes.
        window.Open(_folder.Write("b.pmm", File.ReadAllBytes(EditRecordings.Get("mouse_local").PathOf("before.pmm"))));
        Choose(window, "左腕捩");
        AskedFor(window, Command.EnterValues, 10, 20, 30);
        var (item, twisted) = EditRuleTests.NowOf(Document(window), "左腕捩");
        var axis = BoneDrags.OnlyAxis(Document(window).Models[0], item)!.Value;
        Assert.InRange(Vector3.Cross(new Vector3(twisted.Turn.X, twisted.Turn.Y, twisted.Turn.Z), axis).Length(), 0, 1e-6f);
        Assert.False(twisted.Turn.IsIdentity);
    }

    /// <summary>Many angles mean the same turn: the window begins with those that the boxes show, and the boxes show what was typed into the window.</summary>
    [Fact]
    public void Bone_Values_AreThoseOfTheBoxes()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        foreach (var (axis, text) in new[] { "90", "20", "30" }.Index())
        {
            Enter(window, form => form.Values.Angle[axis], text);
        }

        Assert.Equal(["90.000", "20.000", "30.000"], Boxes());
        Assert.Equal(Boxes(), InWindow());

        // Only X: the others are those that the user has seen.
        Type(80, 20, 30);
        Assert.Equal(BoneAngles.Turn(new Vector3(80, 20, 30)), Now(window, RigModel.SourceParent).Turn);
        Assert.Equal(["80.000", "20.000", "30.000"], Boxes());

        Enter(window, form => form.Values.Angle[0], "100");
        Enter(window, form => form.Values.Angle[1], "0");
        Enter(window, form => form.Values.Angle[2], "0");
        Assert.Equal(["100.000", "0.000", "0.000"], InWindow());

        // The other way round.
        Type(120, 30, 10);
        Assert.Equal(["120.000", "30.000", "10.000"], Boxes());
        Assert.Equal(Boxes(), InWindow());
        Enter(window, form => form.Values.Angle[1], "40");
        Assert.Equal(BoneAngles.Turn(new Vector3(120, 40, 10)), Now(window, RigModel.SourceParent).Turn);
        Type(100, 0, 0);
        Assert.Equal(["100.000", "0.000", "0.000"], Boxes());

        window.Run(Command.Undo);
        Same();
        window.Run(Command.Redo);
        Assert.Equal(["100.000", "0.000", "0.000"], Boxes());
        Same();

        // Another bone and another frame have their own.
        Choose(window, RigModel.Source);
        Same();
        Type(95, 0, 5);
        Assert.Equal(["95.000", "0.000", "5.000"], Boxes());
        Choose(window, RigModel.SourceParent);
        Same();
        window.Run(Command.Register);
        GoTo(window, 7);
        Same();
        Type(100, 5, 5);
        Same();
        GoTo(window, 0);
        Same();

        string[] Boxes() => window.Get(form => form.Values.Angle.Select(box => box.Text).ToArray());

        void Same() => Assert.Equal(Boxes(), InWindow());

        // Looked at and closed again.
        string[] InWindow()
        {
            string[]? starts = null;
            window.Dialogs.Numbers = question =>
            {
                starts = [.. question.Rows[^3..].Select(row => $"{row.Fields[0].Start}")];
                return null;
            };
            window.Run(Command.EnterValues);
            return starts!;
        }

        void Type(params decimal[] angles)
        {
            window.Dialogs.Numbers = question => new([.. question.Rows[..^3].Select(row => row.Fields[0].Start), .. angles], []);
            window.Run(Command.EnterValues);
        }
    }

    /// <summary>To the last digit, also where the number has more than seven or lies in the middle.</summary>
    [Fact]
    public void Bone_Values_AreRoundedAsInTheBoxes()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        var move = new Vector3(12345.678f, 1.0005f, 123.4565f);
        foreach (var place in new[] { move, -move, new Vector3(-0.0001f, 0, 1e6f) })
        {
            window.Do(form => form.Editor.Do("x", d => PoseEdits.SetBone(d, 0, KeySelection.ShownBone(d.Models[0])!.Value, place, Quaternion.Identity)));
            NumbersQuestion? asked = null;
            window.Dialogs.Numbers = question =>
            {
                asked = question;
                return null;
            };
            window.Run(Command.EnterValues);
            Assert.Equal(window.Get(form => form.Values.Place.Select(box => box.Text).ToArray()), asked!.Rows[..3].Select(row => $"{row.Fields[0].Start}"));
        }
    }

    /// <summary>MMD's question without the sentence that is not true here. Nothing happens without a yes, or when something else has come meanwhile.</summary>
    [Fact]
    public void RemoveMorphs_AsksFirst()
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(EditRecordings.Get("range_model").PathOf("before.pmm"))));
        var before = Document(window);
        window.Dialogs.Said.Clear();
        window.Dialogs.Yes = false;
        window.Run(Command.RemoveLipKeys);
        Assert.Same(before, Document(window));
        Assert.Equal((null, ""), (Steps(window).Undo, Notice(window)));
        Assert.DoesNotContain("元に戻せません", window.Dialogs.Said.Single());

        window.Dialogs.Yes = true;
        window.Dialogs.WhileAskedElse = () => window.Do(form => form.Editor.Select(KeySelection.None));
        window.Run(Command.RemoveLipKeys);
        window.Dialogs.WhileAskedElse = null;
        Assert.Null(Steps(window).Undo);
        Assert.Equal(Texts.AnsweredForSomethingElse, Notice(window));
        window.Do(form => form.Notice.Tell(""));

        before = Document(window);
        window.Run(Command.RemoveLipKeys);
        Assert.Equal(Texts.RemovingMorphs(Texts.Lips), Steps(window).Undo);
        var after = Document(window);
        window.Run(Command.Undo);
        Assert.Same(before, Document(window));
        window.Run(Command.Redo);
        Assert.Same(after, Document(window));

        // There is nothing left, so nothing is asked.
        window.Dialogs.Said.Clear();
        window.Run(Command.RemoveLipKeys);
        Assert.Empty(window.Dialogs.Said);
        Assert.Equal(Texts.NoMorphKeys("リップ"), Notice(window));
    }

    [Fact]
    public void Physics_SaysWhatIsMissing()
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(EditRecordings.Get("range_model").PathOf("before.pmm"))));
        window.Run(Command.SelectPhysicsBones);
        window.Run(Command.SelectPhysicsKeys);
        Assert.Null(Steps(window).Undo);

        // As they are already.
        var before = Document(window);
        Convert(window, isOff: false);
        Assert.Equal((null, Texts.AlreadyConverted), (Steps(window).Undo, Notice(window)));
        window.Do(form => form.Notice.Tell(""));
        window.Dialogs.Numbers = _ => null;
        window.Run(Command.ConvertPhysicsKeys);
        Assert.Same(before, Document(window));
        Assert.Equal((null, ""), (Steps(window).Undo, Notice(window)));

        Convert(window, isOff: true);
        var after = Document(window);
        window.Run(Command.Undo);
        Assert.Same(before, Document(window));
        window.Run(Command.Redo);
        Assert.Same(after, Document(window));

        // All of them have 物理オフ now, so none has the X that is looked for.
        window.Do(form => form.Notice.Tell(""));
        window.Do(form => form.Editor.Select(d => WithModel(d, 0, m => m with { Bones = [.. m.Bones.Select(keys => keys.Select(k => k with { IsPhysicsOff = true }).ToImmutableArray())] })));
        window.Run(Command.SelectPhysicsKeys);
        Assert.Equal(Texts.NoPhysicsKeyIsOn, Notice(window));
        Assert.DoesNotContain(Document(window).Models[0].Bones, keys => keys.Any(key => key.IsSelected));
        window.Do(form => form.Notice.Tell(""));
        window.Run(Command.SelectPhysicsBones);
        Assert.Equal("", Notice(window));

        // Without a question where no key is meant.
        window.Dialogs.Numbers = _ => throw new InvalidOperationException();
        ChooseKey(window, "センター", 0);
        window.Run(Command.ConvertPhysicsKeys);
        Assert.Equal(Texts.NoPhysicsKeyChosen, Notice(window));

        // A model without physics: what is chosen stays.
        window.Dispose();
        using var other = Opened();
        before = Document(other);
        foreach (var command in new[] { Command.SelectPhysicsBones, Command.SelectPhysicsKeys })
        {
            other.Do(form => form.Notice.Tell(""));
            other.Run(command);
            Assert.Equal(Texts.NoPhysicsBones, Notice(other));
        }

        Assert.Same(before, Document(other));
    }

    /// <summary>Numbers are for both; the rest is for a model, and only its file says which expressions and bones are meant. While the film plays all is grey.</summary>
    [Fact]
    public void ValueCommands_AreGreyWhereTheyMeanNothing()
    {
        Command[] numbers = [Command.EnterValues, Command.ZeroAngles];
        Command[] kinds =
        [
            Command.RemoveLipKeys, Command.RemoveEyeKeys, Command.RemoveBrowKeys, Command.SelectPhysicsBones, Command.SelectPhysicsKeys, Command.ConvertPhysicsKeys,
        ];
        using (var empty = new PlayerWindow(_gpu.Gpu, _settings, null, _mmd))
        {
            Same(empty, []);
            empty.Do(form => form.Create());
            empty.WaitUntil(form => form.Editor.CanEdit);
            Same(empty, numbers);
        }

        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(EditRecordings.Get("range_model").PathOf("before.pmm"))));
        Choose(window, "センター");
        Same(window, [.. numbers, .. kinds]);
        window.Do(form => form.Editor.Select(d => WithModel(d, 0, m => m with { Now = m.Now with { Bones = [.. m.Now.Bones.Select(b => b with { IsSelected = false })] } })));
        Same(window, kinds);
        window.Run(Command.SwitchMode);
        Same(window, numbers);
        window.Run(Command.SwitchMode);
        Choose(window, "センター");
        Key(window, Keys.P);
        window.WaitUntil(form => form.Session.Playback!.IsPlaying);
        Same(window, []);
        Key(window, Keys.P);
        window.WaitUntil(form => !form.Session.Playback!.IsPlaying);
        OpenChanged(window, d => d with { Models = [d.Models[0] with { File = @"UserFile\Model\other.pmd" }, .. d.Models.Skip(1)] });
        Assert.Null(Document(window).Models[0].Data);
        Same(window, []);

        void Same(PlayerWindow of, Command[] expected) => Assert.Equal(expected.Order(), numbers.Concat(kinds).Where(c => of.Get(form => form.Commands.CanRun(c))).Order());
    }

    /// <summary>A window that asks for no number, only for one of two.</summary>
    [Fact]
    public void NumbersForm_CanHaveAChoice()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                using var form = new NumbersForm(new("題", []) { Choice = new("状態", ["ON (X印)", "OFF"]), Note = Texts.ConvertNote });
                Assert.Equal((true, 0), (form.CanAccept, form.Answer.Choice));
                form.Choice!.SelectedIndex = 1;
                Assert.Equal(1, form.Answer.Choice);
                Assert.Equal("状態", form.Choice.AccessibleName);
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    form.Rescale(dpi);
                    var parts = form.Controls.Cast<Control>().ToArray();
                    Assert.All(parts, part => Assert.True(form.ClientRectangle.Contains(part.Bounds), $"{part.GetType().Name} {part.Text} {part.Bounds} in {form.ClientRectangle}"));
                    Assert.All(parts, part => Assert.DoesNotContain(parts, other => other != part && other.Bounds.IntersectsWith(part.Bounds)));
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
