using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.MainFormTests;
using static FacetStage.Tests.PanelTests;

namespace FacetStage.Tests;

/// <content>The panels of the camera mode in the window, by buttons, boxes, lists and the mouse, and with the files that MMD saved.</content>
public sealed partial class SceneEditTests : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _settings;

    public SceneEditTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _settings = Path.Combine(_folder.Path, "設定", "settings.json");
    }

    public void Dispose() => _folder.Dispose();

    private PlayerWindow Opened(EditRecording recording, string from)
    {
        var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write($"{from}.pmm", File.ReadAllBytes(recording.PathOf(from + ".pmm"))));
        Assert.All(Document(window).Models, m => Assert.NotNull(m.Data));
        return window;
    }

    private static void WorkOnCamera(PlayerWindow window) => Pick(window, form => form.Panels.Model.Models, window.Get(form => (string)form.Panels.Model.Models.Items[0]!));

    private static void ClickRow(PlayerWindow window, string name, bool adds = false) => window.Do(form =>
        form.Side.Timeline.View.ClickRow(form.Side.Timeline.View.Rows.Single(r => r.Name == name), isMark: false, adds));

    private static void EnterAll(PlayerWindow window, Func<MainForm, ValueBox[]> boxes, params string[] texts)
    {
        foreach (var (i, text) in texts.Index())
        {
            Enter(window, form => boxes(form)[i], text);
        }
    }

    /// <summary>What MMD did in the recordings; each step has the file that it begins from. The numbers are those that were typed there.</summary>
    private static readonly Dictionary<string, (string From, string To, Action<PlayerWindow> Act)[]> Scenes = new()
    {
        ["camera_register"] =
        [
            ("before", "after", w =>
            {
                // MMD's boxes kept a part of what stood in them, so that these were the numbers: see chapter 8.
                EnterAll(w, form => form.Values.CameraPlace, "1.5", "12.5", "-3.52");
                EnterAll(w, form => form.Values.CameraAngle, "-10", "-20", "30");
                Enter(w, form => form.Values.CameraDistance, "47");
                Enter(w, form => form.Panels.Camera.ViewAngle.Box, "41");
                Push(w, form => form.Panels.Camera[Command.Perspective]);
                Push(w, form => form.Panels.Camera[Command.RegisterCamera]);
            }),
        ],
        ["camera_follow"] =
        [
            ("before", "after", w =>
            {
                Pick(w, form => form.Panels.Camera.Models, "初音ミク");
                Assert.Equal("センター", w.Get(form => form.Panels.Camera.Bones.Text));
                Pick(w, form => form.Panels.Camera.Bones, "頭");
            }),
            ("after", "after_2", w => Push(w, form => form.Panels.Camera[Command.RegisterCamera])),
            ("after_2", "after_3", w => Pick(w, form => form.Panels.Camera.Models, "なし")),
        ],
        ["light_shadow_gravity"] =
        [
            ("before", "after", w =>
            {
                EnterAll(w, form => Array.ConvertAll(form.Panels.Light.Color, field => field.Box), "101", "151", "201");
                EnterAll(w, form => Array.ConvertAll(form.Panels.Light.Direction, field => field.Box), "0.2", "-0.7", "-0.4");
                Push(w, form => form.Panels.Light[Command.RegisterLight]);
                Push(w, form => form.Panels.Shadow[Command.ShadowMode2]);
                Enter(w, form => form.Panels.Shadow.Range.Box, "7000");
                Push(w, form => form.Panels.Shadow.Register);
            }),
            ("after", "after_2", w =>
            {
                w.Dialogs.Numbers = _ => new([5.5m, 12, 0.3m, -0.8m, 0.1m], [true]);
                w.Run(Command.GravitySettings);
            }),
        ],
        ["accessory_register"] =
        [
            ("before", "after", w =>
            {
                Assert.Equal("negi.x", w.Get(form => form.Panels.Accessory.Accessories.Text));
                EnterAll(w, form => form.Panels.Accessory.Position, "1.5", "2.5", "3.5");
                EnterAll(w, form => form.Panels.Accessory.Turn, "15", "25", "35");
                Enter(w, form => form.Panels.Accessory.Scale, "1.75");
                Enter(w, form => form.Panels.Accessory.Opacity, "0.65");
            }),
            ("after", "after_2", w =>
            {
                Pick(w, form => form.Panels.Accessory.Models, "初音ミク");
                Pick(w, form => form.Panels.Accessory.Bones, "左手首");
            }),
            ("after_2", "after_3", w =>
            {
                Push(w, form => form.Panels.Accessory[Command.AccessoryShadow]);
                Push(w, form => form.Panels.Accessory[Command.RegisterAccessory]);
            }),
        ],
        ["scene_enter"] =
        [
            ("before", "after", w =>
            {
                ClickRow(w, "照明");
                w.Press(form => form.Picture, Keys.Enter);
            }),
            ("after", "after_2", w =>
            {
                ClickRow(w, "重力");
                w.Press(form => form.Picture, Keys.Enter);
            }),
        ],
        ["mouse_far"] =
        [
            ("after_4", "after_5", w =>
            {
                // The distance was typed again there, as it had gone back to that of the key: see the next test.
                WorkOnCamera(w);
                Enter(w, form => form.Values.CameraDistance, "90");
                Hand(w, Wheel, default, -120 << 16);
            }),
        ],
    };

    public static TheoryData<string> SceneNames => [.. Scenes.Keys];

    /// <summary>All of the project is compared, and exactly, but for the place that a bone gives: that is within 0.001.</summary>
    [Theory]
    [MemberData(nameof(SceneNames))]
    public void Scene_MatchesMmd(string name)
    {
        var recording = EditRecordings.Get(name);
        foreach (var (from, to, act) in Scenes[name])
        {
            using var window = Opened(recording, from);
            act(window);
            var (expected, actual) = (recording.Project(to), Document(window));
            if ((name, to) == ("camera_follow", "after_3"))
            {
                // MMD leaves the number of the bone behind when there is no model any more.
                Assert.Equal(-1, expected.CameraNow.Follow.Model);
                BoneModels.Near(expected.CameraNow.Position, actual.CameraNow.Position, 0.001f);
                expected = expected with { CameraNow = expected.CameraNow with { Follow = PmmBoneRef.None, Position = actual.CameraNow.Position } };
            }

            EditRuleTests.Same(expected, actual, $"{name} {to}");
        }
    }

    /// <summary>The same way as in mouse_far, from the file in which the camera has no key: by the list, by the button and by Tab. Undo brings back what MMD loses.</summary>
    [Fact]
    public void CameraMode_IsEnteredAsInMmd()
    {
        var recording = EditRecordings.Get("mouse_far");
        using var window = Opened(recording, "after");
        var own = Document(window).CameraNow;
        Assert.Equal((-8, -90), (own.Position.Y, own.Eye.Z));
        foreach (var enter in new Action[] { () => WorkOnCamera(window), () => window.Run(Command.SwitchMode), () => window.Run(Command.PreviousModel) })
        {
            Pick(window, form => form.Panels.Model.Models, "初音ミク");
            Assert.Equal(own, Document(window).CameraNow);
            enter();
            Assert.Equal((10.5f, -45, true), (Document(window).CameraNow.Position.Y, Document(window).CameraNow.Eye.Z, Document(window).View.IsEditingCamera));
            window.Run(Command.Undo);
            Assert.Equal((own, null), (Document(window).CameraNow, Steps(window).Undo));
        }

        window.Run(Command.Redo);
        Enter(window, form => form.Values.CameraDistance, "90");
        Hand(window, Wheel, default, -120 << 16);
        Assert.Equal(recording.Project("after_5").CameraNow, Document(window).CameraNow);
    }

    /// <summary>
    /// The drags of mouse_camera, step by step, in the picture of the window. The place of the mouse was read every 15 ms, so that up to 2 pixels at the ends are not in the file, and here
    /// each place is rounded to a pixel of the window, up to 1 more.
    /// </summary>
    [Fact]
    public void Camera_DragMatchesMmd()
    {
        var recording = EditRecordings.Get("mouse_camera");
        var file = recording.PathOf("ドラッグ.txt");
        Assert.SkipUnless(File.Exists(file), "「mouse_camera」の ドラッグ.txt がありません。");
        using var window = Opened(recording, "before");
        WorkOnCamera(window);
        window.WaitForPictures(3);
        var scale = Scale(window) / 1.25f;
        const float degree = MathF.PI / 180, pixel = 4;
        (int Button, Point At, Point Mouse)? from = null;
        var (drags, factor) = (0, 1f);
        foreach (var line in File.ReadLines(file).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(l => l.Length > 1))
        {
            if (Array.IndexOf(line, "values") is > 0 and var at)
            {
                LetGo();
                var v = line[(at + 1)..].Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                var now = Document(window).CameraNow;
                if (drags > 0)
                {
                    var (slid, turned) = (Vector3.Distance(now.Position, new(v[0], v[1], v[2])), Vector3.Distance(now.Angle, new Vector3(-v[3], v[4], v[5]) * degree));
                    Assert.True(slid <= (factor * CameraDrags.SlidePerPixel * pixel) + 0.02f, $"{drags}: {slid}");
                    Assert.True(turned <= (CameraDrags.TurnPerPixel * pixel) + (0.1f * degree), $"{drags}: {turned}");
                    Assert.Equal(v[6] - (drags == 10 ? 89 * 6 : 0), 0 - now.Eye.Z, 0.1f * pixel);
                    Assert.Equal(Texts.MovingCamera, Steps(window).Undo);
                }

                // So that what was missed does not add up.
                window.Do(form => form.Editor.Do("記録の値", d => SceneEdits.ChangeCamera(d, now => now with
                {
                    Position = new(v[0], v[1], v[2]), Angle = new Vector3(-v[3], v[4], v[5]) * degree, Eye = new(0, 0, -v[6]),
                })));
                continue;
            }

            if (line.Length < 5)
            {
                continue;
            }

            var button = line[1] switch { "010" => 1, "001" => 2, _ => 0 };
            var (held, mouse) = (int.Parse(line[2], CultureInfo.InvariantCulture), new Point(int.Parse(line[3], CultureInfo.InvariantCulture), int.Parse(line[4], CultureInfo.InvariantCulture)));
            if (from is { } last && last.Button != button)
            {
                LetGo();
            }

            if (button == 0)
            {
                continue;
            }

            var keys = (held / 10 == 1 ? TimelineHand.Shift : 0) | (held % 10 == 1 ? TimelineHand.Ctrl : 0);
            factor = BoneDrag.Factor(held / 10 == 1, held % 10 == 1);
            if (from is not { } start)
            {
                drags++;
                start = (button, new Point(100, 100), mouse);
                from = start;
                Hand(window, button == 1 ? RightDown : MiddleDown, start.At, (button == 1 ? RightHeld : MiddleHeld) | keys);
                continue;
            }

            var to = start.At + new Size((int)MathF.Round((mouse.X - start.Mouse.X) * scale), (int)MathF.Round((mouse.Y - start.Mouse.Y) * scale));
            Hand(window, TimelineHand.MouseMove, to, (button == 1 ? RightHeld : MiddleHeld) | keys);
        }

        Assert.Equal(10, drags);

        void LetGo()
        {
            if (from is { } last)
            {
                Hand(window, last.Button == 1 ? RightUp : MiddleUp, last.At);
                from = null;
            }
        }
    }

    /// <summary>
    /// The plan wanted the picture to stay when the camera begins to follow. MMD does not do that: place, angle and distance become 0 (camera_follow). What stays is where it looks when it stops:
    /// to the place of the bone, in the picture too.
    /// </summary>
    [Fact]
    public void Camera_FollowBone_KeepsThePicture()
    {
        using var window = Opened(EditRecordings.Get("camera_follow"), "after");
        window.WaitForPictures(3);
        var target = window.Session.Pose!.Camera.Target;

        Pick(window, form => form.Panels.Camera.Models, "なし");
        window.WaitForPictures(3);

        BoneModels.Near(target, window.Session.Pose!.Camera.Target, 0.001f);
        Assert.Equal((Texts.ChangingFollowed.ToString(), false), (Steps(window).Undo, window.Get(form => form.Panels.Camera.Bones.Enabled)));
        window.Run(Command.Undo);
        Assert.Equal((0, 3), Document(window).CameraNow.Follow is var follow ? (follow.Model, follow.Bone) : default);

        // Another bone of the same model leaves the numbers, and the same one again is nothing.
        Enter(window, form => form.Values.CameraDistance, "20");
        Assert.Equal(-20, Document(window).CameraNow.Position.Z);
        var before = Document(window);
        Pick(window, form => form.Panels.Camera.Models, "初音ミク");
        Assert.Same(before, Document(window));
        Pick(window, form => form.Panels.Camera.Bones, "センター");
        Assert.Equal(before.CameraNow.Position, Document(window).CameraNow.Position);
    }

    /// <summary>
    /// A model can be exchanged for one without the bone that the camera follows, or be gone. Then the bone is nowhere and the camera looks at its own place, which stays when なし ends it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Camera_FollowingABoneThatIsGone_CanEnd(bool hasModel)
    {
        var file = ProjectPlayTests.Write(_folder, "a", hasSound: false);
        var project = Read(file);
        var bone = project.Models[0].BoneNames.Select(n => n.Text).ToList().IndexOf(RigModel.SourceParent);
        var place = new Vector3(1, 2, -33);
        project = project with
        {
            CameraNow = project.CameraNow with { Position = place, Eye = place, Follow = new PmmBoneRef(project.Models[0].Number, bone) },
            View = project.View with { IsEditingCamera = true },
        };
        var written = new MemoryStream();
        Formats.PmmWriter.Write(written, project);
        _folder.Write("a.pmm", written.ToArray());
        var model = Path.Combine(_folder.Path, "a.pmx");
        if (hasModel)
        {
            File.WriteAllBytes(model, Renamed(File.ReadAllBytes(model), RigModel.SourceParent, "付与元の姉"));
        }
        else
        {
            File.Delete(model);
        }

        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(file);
        window.WaitForPictures(3);
        Assert.Equal((hasModel, bone), (Document(window).Models[0].Data is not null, Document(window).CameraNow.Follow.Bone));
        Assert.DoesNotContain(Document(window).Models[0].Data?.Bones ?? [], b => b.Name == RigModel.SourceParent);

        Pick(window, form => form.Panels.Camera.Models, Texts.FollowsNone);

        var now = Document(window).CameraNow;
        Assert.Equal((PmmBoneRef.None, place, new Vector3(0, 0, -20)), (now.Follow, now.Position, now.Eye));
        Assert.Equal((Texts.ChangingFollowed.ToString(), ""), (Steps(window).Undo, window.Get(form => form.Notice.Message)));
        window.Run(Command.Undo);
        Assert.Equal((bone, null), (Document(window).CameraNow.Follow.Bone, Steps(window).Undo));

        static byte[] Renamed(byte[] file, string from, string to)
        {
            var found = 0;
            foreach (var encoding in new[] { System.Text.Encoding.Unicode, System.Text.Encoding.UTF8 })
            {
                var (old, name) = (encoding.GetBytes(from), encoding.GetBytes(to));
                for (int at; (at = file.AsSpan().IndexOf(old)) >= 0; found++)
                {
                    name.CopyTo(file, at);
                }
            }

            Assert.True(found > 0);
            return file;
        }
    }

    /// <summary>Several rows are chosen with Shift or Ctrl; Enter registers just these, in one step.</summary>
    [Fact]
    public void Enter_RegistersTheRedRows()
    {
        using (var hand = new TimelineHand(At(20)))
        {
            hand.ClickName("照明");
            hand.ClickName("重力", keys: TimelineHand.Ctrl);
            Assert.Equal(["照明", "重力"], hand.View.Rows.Where(r => r.IsSelected).Select(r => r.Name));
        }

        using var window = Opened(EditRecordings.Get("scene_enter"), "before");
        var before = Document(window);
        ClickRow(window, "セルフ影");
        ClickRow(window, "重力", adds: true);
        window.Press(form => form.Picture, Keys.Enter);

        var after = Document(window);
        Assert.Equal([40], after.SelectedFrames(SelfShadow));
        Assert.Equal([40], after.SelectedFrames(Gravity));
        Assert.All(new[] { Camera, Light, Hat, Hat with { Owner = 1 } }, track => Assert.Equal((before.Keys(track).Count(), 0), (after.Keys(track).Count(), after.SelectedFrames(track).Length)));
        Assert.Equal(Texts.RegisteringRows, Steps(window).Undo);
        window.Run(Command.Undo);
        Assert.Null(Steps(window).Undo);
        ClickRow(window, "照明");
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Equal(Texts.Registering(Texts.LightRow), Steps(window).Undo);
    }

    /// <summary>The panels are for the camera mode alone. The strip below the picture has the numbers of the camera.</summary>
    [Fact]
    public void Panels_AreForTheCameraMode()
    {
        Command[] all =
        [
            Command.ResetCamera, Command.Perspective, Command.RegisterCamera, Command.ResetLight, Command.RegisterLight, Command.ShadowOff, Command.ShadowMode1, Command.ShadowMode2,
            Command.RegisterSelfShadow, Command.ShowAccessory, Command.AccessoryShadow, Command.AdditiveAccessory, Command.RegisterAccessory,
        ];
        using var window = Opened(EditRecordings.Get("light_shadow_gravity"), "before");
        Assert.Equal(all, all.Where(CanRun));
        Assert.True(CanRun(Command.LoadAccessory) && CanRun(Command.RemoveAccessory));
        Assert.True(CanRun(Command.GravitySettings));
        Assert.Equal((true, false), window.Get(form => (form.Values.CameraDistance.Visible, form.Values.Place[0].Visible)));
        Assert.Equal(["3.50", "11.00", "-2.00", "-12.00", "-25.00", "5.00", "52.00"], window.Get(form => form.Values.CameraBoxes.Select(box => box.Text).ToArray()));

        // As in MMD the light and the shadow are those of the keys when a file is opened (control_stage).
        Assert.Equal(["126", "156", "196"], window.Get(form => form.Panels.Light.Color.Select(field => field.Box.Text).ToArray()));
        Assert.Equal(("37", "4900"), window.Get(form => (form.Panels.Camera.ViewAngle.Box.Text, form.Panels.Shadow.Range.Box.Text)));

        window.Run(Command.SwitchMode);
        Assert.DoesNotContain(all, CanRun);
        Assert.True(CanRun(Command.GravitySettings));
        Assert.Equal((false, true), window.Get(form => (form.Values.CameraDistance.Visible, form.Values.Place[0].Visible)));

        bool CanRun(Command command) => window.Get(form => form.Commands.CanRun(command));
    }

    /// <summary>One drag of a slider is one step, and Esc in the middle of it brings back what was.</summary>
    [Fact]
    public void Sliders_AreOneStep()
    {
        using var window = Opened(EditRecordings.Get("light_shadow_gravity"), "before");
        var before = Document(window);
        Slide(form => form.Panels.Camera.ViewAngle.Slider, d => d.View.ViewAngle, Texts.ChangingViewAngle);
        Slide(form => form.Panels.Light.Color[1].Slider, d => d.LightNow.Color.Y, Texts.ChangingLight);
        Slide(form => form.Panels.Light.Direction[2].Slider, d => d.LightNow.Direction.Z, Texts.ChangingLight);
        Slide(form => form.Panels.Shadow.Range.Slider, d => d.Settings.SelfShadowDistance, Texts.ChangingSelfShadow);

        void Slide(Func<MainForm, FrameSlider> slider, Func<PmmDocument, float> get, string name)
        {
            var wide = window.Get(form => slider(form).Width);
            foreach (var isKept in new[] { false, true })
            {
                window.Mouse(slider, TimelineHand.LeftDown, LeftHeld, wide / 5);
                var first = get(Document(window));
                window.Mouse(slider, TimelineHand.MouseMove, LeftHeld, wide * 2 / 5);
                Assert.NotEqual(first, get(Document(window)));
                if (!isKept)
                {
                    window.Press(form => form.Picture, Keys.Escape);
                    Assert.Equal((get(before), null), (get(Document(window)), Steps(window).Undo));
                }

                window.Mouse(slider, TimelineHand.LeftUp, 0, wide * 2 / 5);
            }

            Assert.NotEqual(get(before), get(Document(window)));
            Assert.Equal(name, Steps(window).Undo);
            window.Run(Command.Undo);
            Assert.Equal((get(before), null), (get(Document(window)), Steps(window).Undo));
        }
    }

    /// <summary>A number that nobody confirmed is taken by Tab, which goes on to the next box, and by saving. What is not possible is said with its limits.</summary>
    [Fact]
    public void Numbers_AsInTheBonePanel()
    {
        using var window = Opened(EditRecordings.Get("accessory_register"), "before");
        Type(window, form => form.Values.CameraPlace[0], "7.5");
        window.Press(form => form.Values.CameraPlace[0], Keys.Tab);
        Assert.Equal((7.5f, true), (Document(window).CameraNow.Position.X, window.Get(form => form.Values.CameraPlace[1].Focused || form.ActiveControl == form.Values.CameraPlace[1])));

        Enter(window, form => form.Panels.Camera.ViewAngle.Box, "126");
        Assert.Equal((37f, Texts.WrongNumber(1, 125)), (Document(window).View.ViewAngle, window.Get(form => form.Notice.Message)));
        Enter(window, form => form.Panels.Accessory.Opacity, "1.5");
        Assert.Equal(Texts.WrongNumber(0, 1), window.Get(form => form.Notice.Message));

        Type(window, form => form.Panels.Accessory.Scale, "2.25");
        window.Run(Command.Save);
        Assert.Equal(2.25f, Read(Path.Combine(_folder.Path, "before.pmm")).Accessories[0].Now.Size);

        // Half typed for one accessory it is not taken for another.
        Pick(window, form => form.Panels.Accessory.Accessories, "nekomimi.x");
        Assert.Equal((1, "2.300"), (Document(window).AccessoryPanel.Selected, window.Get(form => form.Panels.Accessory.Scale.Text)));
        Push(window, form => form.Panels.Accessory[Command.ShowAccessory]);
        Push(window, form => form.Panels.Accessory[Command.AdditiveAccessory]);
        Assert.Equal((Document(window).Accessories[1].Now.IsVisible, true),
            window.Get(form => (form.Panels.Accessory[Command.ShowAccessory].IsPressed, form.Panels.Accessory[Command.AdditiveAccessory].IsPressed)));
        Pick(window, form => form.Panels.Accessory.Models, Texts.ParentGround);
        Assert.False(window.Get(form => form.Panels.Accessory.Bones.Enabled));
    }

    /// <summary>重力設定 says that the noise is only stored. 閉じる changes nothing, and neither does an answer that was meant for a project as it is no more.</summary>
    [Fact]
    public void Gravity_IsAskedFor()
    {
        using var window = Opened(EditRecordings.Get("light_shadow_gravity"), "before");
        NumbersQuestion? asked = null;
        window.Dialogs.Numbers = question =>
        {
            asked = question;
            return null;
        };
        var before = Document(window);
        window.Run(Command.GravitySettings);
        Assert.Same(before, Document(window));
        Assert.Equal(("", Texts.RegisterButton, false), (asked!.Note, asked.Accept, asked.NeedsMark));
        Assert.Equal([7.7m, 17, 0.2m, -0.9m, 0.3m], asked.Rows.SelectMany(row => row.Fields).Select(field => field.Start));

        // Taken as they are they are the same to the last bit.
        window.Dialogs.Numbers = question => new([.. question.Rows.SelectMany(row => row.Fields).Select(field => field.Start)], question.AreOn!);
        window.Run(Command.GravitySettings);
        Assert.Equal((before.GravityNow, Texts.Registering(Texts.GravityRow).ToString()), (Document(window).GravityNow, Steps(window).Undo));
        Assert.Equal([40], Document(window).SelectedFrames(Gravity));

        window.Dialogs.Numbers = _ =>
        {
            window.Do(form => form.Editor.GoTo(41));
            return new([1, 1, 1, 1, 1], [true]);
        };
        window.Run(Command.GravitySettings);
        Assert.Equal(Texts.AskedForSomethingElse, window.Get(form => form.Notice.Message));
        Assert.DoesNotContain(Document(window).Keys(Gravity), key => key.Frame == 41);
    }

    /// <summary>初期化, and the mode of the shadow, although no key and no file has it.</summary>
    [Fact]
    public void Panels_ShowWhatIsOfNow()
    {
        using var window = Opened(EditRecordings.Get("light_shadow_gravity"), "before");
        foreach (var command in ShadowPanel.Modes.Reverse())
        {
            Push(window, form => form.Panels.Shadow[command]);
            Assert.Equal([command], window.Get(form => ShadowPanel.Modes.Where(c => form.Panels.Shadow[c].IsPressed).ToArray()));
        }

        Push(window, form => form.Panels.Camera[Command.ResetCamera]);
        Push(window, form => form.Panels.Light[Command.ResetLight]);
        var (fresh, now) = (ModelEdits.NewProject(), Document(window));
        Assert.Equal((fresh.CameraNow, fresh.LightNow, fresh.View.ViewAngle), (now.CameraNow, now.LightNow, now.View.ViewAngle));
    }
}
