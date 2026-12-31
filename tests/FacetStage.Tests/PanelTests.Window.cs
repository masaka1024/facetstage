using System.Drawing;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.MainFormTests;

namespace FacetStage.Tests;

/// <content>The panels in the window, by buttons, keys and the mouse.</content>
public sealed partial class PanelTests : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _settings, _mmd;

    public PanelTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _settings = Path.Combine(_folder.Path, "設定", "settings.json");
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        _mmd = Path.Combine(_folder.Path, "MMD");
    }

    public void Dispose() => _folder.Dispose();

    /// <summary>With the first model to be worked on.</summary>
    private PlayerWindow Opened(string? project = null, string? mmd = null, TimeProvider? clock = null)
    {
        var window = new PlayerWindow(_gpu.Gpu, _settings, null, mmd ?? _mmd, clock: clock);
        window.Open(project ?? ProjectPlayTests.Write(_folder, "a"));
        window.Do(form => form.Editor.Select(document => document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } }));
        return window;
    }

    internal static PmmDocument Document(PlayerWindow window) => window.Get(form => form.Editor.Edit!.Document);

    internal static void Push(PlayerWindow window, Func<MainForm, Button> button) => window.Do(form =>
    {
        Assert.True(button(form).Enabled, $"{button(form).Text} is grey.");
        button(form).PerformClick();
    });

    private static void Choose(PlayerWindow window, params string[] bones) => window.Do(form => form.Editor.Select(d => KeySelection.Bones(d, d.View.SelectedModel,
        [.. bones.Select(bone => d.Models[d.View.SelectedModel].BoneNames.Select(n => n.Text).ToList().IndexOf(bone))], SelectMode.Only)));

    /// <summary>Letter by letter over what stands in the box; nothing is confirmed.</summary>
    internal static void Type(PlayerWindow window, Func<MainForm, ValueBox> box, string text)
    {
        window.Do(form =>
        {
            form.ActiveControl = box(form);
            box(form).SelectAll();
        });
        foreach (var letter in text)
        {
            window.Press(box, letter switch { '-' => Keys.OemMinus, '.' => Keys.OemPeriod, ' ' => Keys.Space, _ => (Keys)char.ToUpperInvariant(letter) }, letter);
        }
    }

    internal static void Enter(PlayerWindow window, Func<MainForm, ValueBox> box, string text)
    {
        Type(window, box, text);
        window.Press(box, Keys.Enter);
    }

    /// <summary>As Windows says it when the user has chosen in a list.</summary>
    internal static void Pick(PlayerWindow window, Func<MainForm, PanelCombo> list, string name) => window.Do(form =>
    {
        const int choose = 0x14E, reflected = 0x2000 + 0x111, changed = 1, committed = 9;
        var combo = list(form);
        var at = combo.Items.Cast<string>().ToList().IndexOf(name);
        Assert.True(combo.Enabled && at >= 0, $"{name} is not in {string.Join(", ", combo.Items.Cast<string>())}");
        PlayerWindow.Send(Message.Create(combo.Handle, choose, at, 0));
        PlayerWindow.Send(Message.Create(combo.Handle, reflected, changed << 16, combo.Handle));
        PlayerWindow.Send(Message.Create(combo.Handle, reflected, committed << 16, combo.Handle));
    });

    private static void OnCurve(PlayerWindow window, int message, Point at) => window.Do(form =>
        PlayerWindow.Send(Message.Create(form.Panels.Curve.View.Handle, message, message == TimelineHand.LeftUp ? 0 : LeftHeld, (at.Y << 16) | (at.X & 0xFFFF))));

    /// <summary>One key alone, or with Shift another one.</summary>
    private static void ChooseKey(PlayerWindow window, string bone, int frame, bool adds = false) => window.Do(form => form.Editor.Select(d => KeySelection.Keys(
        d, [new TrackRef(TrackKind.Bone, d.View.SelectedModel, EditRuleTests.NowOf(d, bone).Item)], frame, frame, adds ? SelectMode.Add : SelectMode.Only)));

    /// <summary>
    /// The window does with its buttons, fields and lists what MMD did in the recordings. What the timeline, the frame and the undo of MMD add is in <see cref="EditRuleTests"/>. Each step has the
    /// file that it begins from, when that is not the one before, as MMD saved in between.
    /// </summary>
    private static readonly Dictionary<string, (string From, string To, Action<PlayerWindow> Act)[]> Panels = new()
    {
        ["register_auto_on"] = [("before", "after", w => Push(w, form => form.Panels.Bone[Command.Register]))],
        ["register_auto_off"] =
        [
            ("before", "after", w =>
            {
                Push(w, form => form.Panels.Curve[Command.AutomaticCurves]);
                Push(w, form => form.Panels.Bone[Command.WithPhysics]);
                Push(w, form => form.Panels.Bone[Command.Register]);
            }),
        ],
        ["register_morph_display"] =
        [
            ("before", "after", w =>
            {
                Pick(w, form => form.Panels.Morph[Command.RegisterLips].Names, "あ");
                Push(w, form => form.Panels.Morph[Command.RegisterLips].Register);
                Push(w, form => form.Panels.Model[Command.RegisterDisplay]);
            }),
        ],
        ["register_all_morphs"] = [("before", "after", w => w.Press(form => form.Picture, Keys.H)), ("after", "after_2", w => w.Run(Command.ResetMorphs))],
        ["pose_numbers"] =
        [
            ("before", "after", w =>
            {
                w.Do(form => form.Editor.Select(d => EditRuleTests.SelectBone(d, "センター")));
                foreach (var (i, text) in new[] { "1.25", "-2.5", "3.75" }.Index())
                {
                    Enter(w, form => form.Values.Place[i], text);
                }

                foreach (var (i, text) in new[] { "20", "30", "40" }.Index())
                {
                    Enter(w, form => form.Values.Angle[i], text);
                }
            }),
            ("after", "after_2", w => w.Press(form => form.Picture, Keys.S)),
        ],
        ["pose_mirror"] =
        [
            ("before", "after", w =>
            {
                Push(w, form => form.Panels.Bone[Command.CopyPose]);
                Push(w, form => form.Panels.Bone[Command.PastePoseMirrored]);
            }),
        ],
        ["curve_linear"] =
        [
            ("before", "after", w => Push(w, form => form.Panels.Curve[Command.StraightCurve])),
            ("after_undo", "after_2", w =>
            {
                // やり直し came between in MMD, which loses what was changed without a key: chapter 7.
                w.Do(form => form.Editor.Do("x", NowEdits.Shown));
                Pick(w, form => form.Panels.Curve.Targets, "すべて");
                Push(w, form => form.Panels.Curve[Command.StraightCurve]);
            }),
        ],
        ["curve_copy"] =
        [
            ("before", "after", w =>
            {
                ChooseKey(w, "頭", 52);
                Push(w, form => form.Panels.Curve[Command.CopyCurve]);
                ChooseKey(w, "首", 60);
                Push(w, form => form.Panels.Curve[Command.PasteCurve]);
            }),
        ],
        ["curve_drag"] =
        [
            ("before", "after", w =>
            {
                ChooseKey(w, "頭", 52);
                ChooseKey(w, "首", 60, adds: true);
                Assert.Equal(2, w.Get(form => form.Panels.Curve.View.Curves.Length));
                Push(w, form => form.Panels.Curve[Command.StraightCurve]);
                DragPoint(w, 0, new KeyCurve(37, 27, 0, 0));
            }),
            ("after", "after_2", w => DragPoint(w, 1, null)),
        ],
    };

    /// <param name="to">Where to; null for far beyond the upper right corner.</param>
    private static void DragPoint(PlayerWindow window, int point, KeyCurve? to)
    {
        var (from, goal) = window.Get(form =>
        {
            var view = form.Panels.Curve.View;
            var start = view.PlaceOf(Assert.Single(view.Curves), point);
            return (start, to is { } curve ? view.PlaceOf(curve, 0) : new Point(view.Width + 55, -50));
        });
        OnCurve(window, TimelineHand.LeftDown, from);
        OnCurve(window, TimelineHand.MouseMove, new Point((from.X + goal.X) / 2, (from.Y + goal.Y) / 2));
        OnCurve(window, TimelineHand.MouseMove, goal);
        OnCurve(window, TimelineHand.LeftUp, goal);
    }

    public static TheoryData<string> PanelNames => [.. Panels.Keys];

    /// <summary>Bones within 0.001 and expressions within 0.0001, keys and curves exactly.</summary>
    [Theory]
    [MemberData(nameof(PanelNames))]
    public void Panels_MatchMmd(string name)
    {
        var recording = EditRecordings.Get(name);
        foreach (var (from, to, act) in Panels[name])
        {
            var file = _folder.Write($"{name}_{from}.pmm", File.ReadAllBytes(recording.PathOf(from + ".pmm")));
            using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
            window.Open(file);
            Assert.All(Document(window).Models, m => Assert.NotNull(m.Data));
            act(window);
            Matches(recording.Project(to), Document(window), $"{name} {to}");
        }
    }

    private static void Matches(PmmDocument expected, PmmDocument actual, string what)
    {
        if (what is "curve_copy after" or "curve_drag after")
        {
            // The one difference that is meant: when a curve changes MMD goes on showing the bone as it stood, until the frame changes, and we show it at once. (A project that is opened
            // with such a bone keeps it so, in both.)
            const string bone = "首";
            var (item, stale) = EditRuleTests.NowOf(EditRecordings.Get(what.Split(' ')[0]).Before, bone);
            Assert.Equal(stale.Turn, EditRuleTests.NowOf(expected, bone).Now.Turn);
            var fresh = new NowValues(expected).At(expected.Settings.CurrentFrame).Models[expected.View.SelectedModel].Now.Bones[item];
            expected = WithModel(expected, expected.View.SelectedModel, m => m with { Now = m.Now with { Bones = m.Now.Bones.SetItem(item, m.Now.Bones[item] with { Turn = fresh.Turn, Move = fresh.Move }) } });
        }

        foreach (var (model, own) in expected.Models.Zip(actual.Models))
        {
            Assert.All(model.Now.Bones.Zip(own.Now.Bones), b => Assert.InRange((b.First.Move - b.Second.Move).Length(), 0, 0.001f));
            Assert.All(model.Now.Morphs.Zip(own.Now.Morphs), m => Assert.InRange(MathF.Abs(m.First - m.Second), 0, 0.0001f));
        }

        EditRuleTests.Same(expected, actual, what);
    }

    /// <summary>From taking hold of it to letting it go it is one step, the picture goes along, and Esc brings back what was. Arrows and a click on the line too.</summary>
    [Fact]
    public void Slider_IsOneUndo()
    {
        using var window = Opened();
        Pick(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Names, RigModel.BoneMorph);
        FrameSlider Slider(MainForm form) => form.Panels.Morph[Command.RegisterOtherMorph].Slider;
        var wide = window.Get(form => Slider(form).Width);
        window.Do(form => form.ActiveControl = Slider(form));
        window.Mouse(Slider, TimelineHand.LeftDown, LeftHeld, wide / 4);
        var first = Weight(window);
        Assert.InRange(first, 0.1f, 0.4f);
        window.Mouse(Slider, TimelineHand.MouseMove, LeftHeld, wide / 2);
        window.WaitForPictures(3);
        Assert.InRange(window.Session.Pose!.Document.Models[0].Now.Morphs[0], 0.4f, 0.6f);
        window.Mouse(Slider, TimelineHand.MouseMove, LeftHeld, wide * 3 / 4);
        window.Mouse(Slider, TimelineHand.LeftUp, 0, wide * 3 / 4);
        Assert.InRange(Weight(window), 0.6f, 0.9f);
        Assert.Equal((Texts.ChangingMorph, null, "*a.pmm - FacetStage"), Steps(window));
        Assert.Equal(Weight(window), float.Parse(window.Get(form => form.Panels.Morph[Command.RegisterOtherMorph].Box.Text)), 0.0006f);
        window.Run(Command.Undo);
        Assert.Equal((0, null, Texts.ChangingMorph), (Weight(window), Steps(window).Undo, Steps(window).Redo));
        Assert.Equal(0, window.Get(form => Slider(form).Value));

        // Given up in the middle: nothing was, and what the mouse does then is nothing either.
        window.Mouse(Slider, TimelineHand.LeftDown, LeftHeld, wide / 4);
        window.Press(form => form.Picture, Keys.Escape);
        window.Mouse(Slider, TimelineHand.MouseMove, LeftHeld, wide / 2);
        window.Mouse(Slider, TimelineHand.LeftUp, 0, wide / 2);
        Assert.Equal((0, null, Texts.ChangingMorph, 0), (Weight(window), Steps(window).Undo, Steps(window).Redo, window.Get(form => Slider(form).Value)));
        window.Press(Slider, Keys.Right);
        Assert.Equal((0.01f, Texts.ChangingMorph.ToString()), (Weight(window), Steps(window).Undo));
        window.Run(Command.Undo);
        Assert.Null(Steps(window).Undo);
    }

    private static float Weight(PlayerWindow window, int morph = 0) => Document(window).Models[0].Now.Morphs[morph];

    /// <summary>What is no number, or is too much, changes nothing and is said in the notice, without a window in the way. Esc brings the old number back; leaving the box takes a new one.</summary>
    [Fact]
    public void BadNumber_KeepsTheOld()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        ValueBox Box(MainForm form) => form.Values.Place[1];
        Enter(window, Box, "2.5");
        Assert.Equal((2.5f, "2.500"), (Now(window, RigModel.SourceParent).Move.Y, window.Get(form => Box(form).Text)));
        var before = Document(window);
        foreach (var bad in new[] { "abc", "1,5", "NaN", "1e30", "", "--1", "∞" })
        {
            window.Do(form => form.Notice.Tell(""));
            Type(window, Box, "0");
            window.Do(form => Box(form).Text = bad);
            window.Press(Box, Keys.Enter);
            Assert.Same(before, Document(window));
            Assert.Equal("2.500", window.Get(form => Box(form).Text));
            Assert.Contains("正しい数ではない", window.Get(form => form.Notice.Message));
        }

        Assert.Empty(window.Dialogs.Said);
        Type(window, Box, "7");
        window.Press(Box, Keys.Escape);
        Assert.Equal("2.500", window.Get(form => Box(form).Text));
        window.Do(form => form.ActiveControl = form.Picture);
        Assert.Same(before, Document(window));

        // Going into the next box and out of it takes nothing but what was typed.
        Type(window, Box, "-0.125");
        window.Press(Box, Keys.Tab);
        window.Do(form => form.ActiveControl = form.Picture);
        Assert.Equal(new Vector3(0, -0.125f, 0), Now(window, RigModel.SourceParent).Move);
        Assert.Equal(Texts.EnteringNumber, Steps(window).Undo);
        window.Run(Command.Undo);
        Assert.Same(before, Document(window));

        // A weight is from 0 to 1.
        Pick(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Names, RigModel.BoneMorph);
        Enter(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Box, "1.5");
        Assert.Equal(0, Weight(window));
        Assert.Contains("0から1", window.Get(form => form.Notice.Message));
        Enter(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Box, ".25");
        Assert.Equal(0.25f, Weight(window));
    }

    /// <summary>Letters that mean something to the window mean nothing to it while somebody writes. What the menus do takes the number that is half typed first.</summary>
    [Fact]
    public void Typing_KeysStayInTheField()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        var before = Document(window);
        ValueBox Box(MainForm form) => form.Values.Angle[0];
        foreach (var key in new[] { Keys.P, Keys.Space, Keys.S, Keys.A, Keys.H, Keys.L, Keys.Delete, Keys.Left, Keys.Right, Keys.Enter, Keys.OemCloseBrackets })
        {
            window.Press(Box, key);
            Assert.False(window.Playback.IsPlaying);
            Assert.Same(before, Document(window));
        }

        Type(window, Box, "12");
        window.Press(Box, Keys.Control | Keys.S);
        Assert.Equal("a.pmm - FacetStage", Title(window));
        BoneModels.Near(new Vector3(12, 0, 0), BoneAngles.Of(Now(window, RigModel.SourceParent).Turn), 0.001f);

        // Two were typed one after the other; each stands on what the other left.
        Enter(window, form => form.Values.Angle[1], "-34.5");
        Enter(window, form => form.Values.Angle[2], "56");
        BoneModels.Near(new Vector3(12, -34.5f, 56), BoneAngles.Of(Now(window, RigModel.SourceParent).Turn), 0.001f);

        // A press on the timeline or a button takes it, too, for the bone that was meant.
        Type(window, form => form.Values.Place[0], "3");
        window.Run(Command.SelectAllBones);
        Assert.Equal(3, Now(window, RigModel.SourceParent).Move.X);
        Assert.False(window.HasFocus);
    }

    /// <summary>Angles that the turn alone would show as others stay as they were typed, and Ctrl+Z in the box takes back the number that was confirmed, or first what is half typed.</summary>
    [Fact]
    public void Typing_ManyAnglesAndUndo()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        Enter(window, form => form.Values.Angle[0], "120");
        Enter(window, form => form.Values.Angle[1], "30");
        Assert.Equal(["120.000", "30.000", "0.000"], Shown());
        Assert.InRange(MathF.Abs(Quaternion.Dot(BoneAngles.Turn(new Vector3(120, 30, 0)), Now(window, RigModel.SourceParent).Turn)), 0.99999f, 1.00001f);
        window.Press(form => form.Values.Angle[1], Keys.Control | Keys.Z);
        Assert.Equal((Texts.EnteringNumber.ToString(), Texts.EnteringNumber.ToString()), (Steps(window).Undo, Steps(window).Redo));
        Assert.InRange(MathF.Abs(Quaternion.Dot(BoneAngles.Turn(new Vector3(120, 0, 0)), Now(window, RigModel.SourceParent).Turn)), 0.99999f, 1.00001f);
        window.Press(form => form.Values.Angle[1], Keys.Control | Keys.Y);
        Assert.Equal(["120.000", "30.000", "0.000"], Shown());

        string[] Shown() => window.Get(form => form.Values.Angle.Select(box => box.Text).ToArray());
    }

    /// <summary>While the film plays all of it is grey and nothing changes; afterwards it can be used again.</summary>
    [Fact]
    public void ReadOnlyFrame_WhilePlaying()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        Pick(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Names, RigModel.BoneMorph);
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], 0, 0, SelectMode.Only)));
        Assert.All(Parts(window), part => Assert.True(part.IsEnabled, part.Name));
        var before = Document(window);
        window.Press(form => form.Picture, Keys.P);
        window.WaitUntil(form => form.Session.Playback!.IsPlaying);
        Assert.All(Parts(window), part => Assert.False(part.IsEnabled, part.Name));
        var point = window.Get(form => form.Panels.Curve.View.PlaceOf(form.Panels.Curve.View.Curves[0], 0));
        OnCurve(window, TimelineHand.LeftDown, point);
        OnCurve(window, TimelineHand.MouseMove, point + new Size(20, -20));
        OnCurve(window, TimelineHand.LeftUp, point);
        foreach (var command in new[] { Command.Register, Command.RegisterDisplay, Command.ResetBones, Command.StraightCurve, Command.CopyPose, Command.WithPhysics, Command.SelectAllBones })
        {
            window.Run(command);
        }

        Assert.Same(before, Document(window));
        window.Press(form => form.Picture, Keys.P);
        Assert.All(Parts(window), part => Assert.True(part.IsEnabled, part.Name));

        static (string Name, bool IsEnabled)[] Parts(PlayerWindow window) => window.Get(form =>
        {
            var (panels, other) = (form.Panels, form.Panels.Morph[Command.RegisterOtherMorph]);
            Control[] all =
            [
                .. form.Values.Place, .. form.Values.Angle, other.Box, other.Slider, other.Names, other.Register, other.After, panels.Curve.View, panels.Curve.Targets, panels.Curve[Command.StraightCurve],
                panels.Model.Models, panels.Model.Iks, panels.Model[Command.ShowModel], panels.Model[Command.RegisterDisplay], panels.Bone[Command.Register], panels.Bone[Command.CopyPose],
                panels.Bone[Command.WithPhysics],
            ];
            return all.Select(part => ($"{part.Name}{part.Text}", part.Enabled)).ToArray();
        });
    }

    /// <summary>Both points, there and back, given up, and pulled out of the picture: one step or none.</summary>
    [Fact]
    public void CurveView_IsDragged()
    {
        using var window = Opened();
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], 9000, 9000, SelectMode.Only)));
        var before = Document(window);
        var start = Curve();
        var from = window.Get(form => form.Panels.Curve.View.PlaceOf(start, 0));
        OnCurve(window, TimelineHand.LeftDown, from + new Size(2, 1));
        OnCurve(window, TimelineHand.MouseMove, from + new Size(22, -9));
        Assert.True(Curve().X1 > start.X1 && Curve().Y1 > start.Y1 && Curve().X2 == start.X2 && Curve().Y2 == start.Y2, $"{Curve()}");
        OnCurve(window, TimelineHand.MouseMove, from + new Size(2, 1));
        OnCurve(window, TimelineHand.LeftUp, from + new Size(2, 1));
        Assert.Same(before, Document(window));
        Assert.Null(Steps(window).Undo);

        OnCurve(window, TimelineHand.LeftDown, from);
        OnCurve(window, TimelineHand.MouseMove, new Point(-500, 900));
        Assert.Equal((0, 0), (Curve().X1, Curve().Y1));
        window.Press(form => form.Picture, Keys.Escape);
        OnCurve(window, TimelineHand.MouseMove, from + new Size(9, 9));
        OnCurve(window, TimelineHand.LeftUp, from);
        Assert.Same(before, Document(window));

        DragPoint(window, 1, null);
        Assert.Equal(start with { X2 = 127, Y2 = 127 }, Curve());
        Assert.Equal(Texts.ChangingCurve, Steps(window).Undo);
        window.Run(Command.Undo);
        Assert.Same(before, Document(window));

        // Beside the points nothing is held.
        OnCurve(window, TimelineHand.LeftDown, new Point(from.X, from.Y - 40));
        OnCurve(window, TimelineHand.MouseMove, new Point(from.X + 30, from.Y));
        OnCurve(window, TimelineHand.LeftUp, from);
        Assert.Same(before, Document(window));

        KeyCurve Curve() => Assert.Single(window.Get(form => form.Panels.Curve.View.Curves));
    }

    /// <summary>All curves of one key go to another one, each to its own.</summary>
    [Fact]
    public void Curve_AllAreCopied()
    {
        using var window = Opened();
        window.Do(form => form.Editor.Do("x", d => WithModel(d, 0, m => m with { Bones = m.Bones.SetItem(0, [m.Bones[0][0] with { Interpolation = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16] }, m.Bones[0][1]]) })));
        Key(0);
        Pick(window, form => form.Panels.Curve.Targets, "すべて");
        Push(window, form => form.Panels.Curve[Command.CopyCurve]);
        Key(9000);
        Push(window, form => form.Panels.Curve[Command.PasteCurve]);
        var keys = Document(window).Models[0].Bones[0];
        Assert.True(keys[0].Interpolation.AsSpan().SequenceEqual(keys[1].Interpolation.AsSpan()));
        Assert.Equal(Texts.PastingCurve, Steps(window).Undo);

        // In camera mode the list has more, and what it had for the bones comes back.
        window.Run(Command.SwitchMode);
        Assert.Equal(7, window.Get(form => form.Panels.Curve.Targets.Items.Count));
        Pick(window, form => form.Panels.Curve.Targets, "視野角");
        window.Run(Command.SwitchMode);
        Assert.Equal((5, "すべて"), window.Get(form => (form.Panels.Curve.Targets.Items.Count, form.Panels.Curve.Targets.Text)));

        void Key(int frame) => window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], frame, frame, SelectMode.Only)));
    }

    /// <summary>What it switches is seen, is one step each, and is registered with its button alone.</summary>
    [Fact]
    public void ModelPanel_ShowsAndSwitches()
    {
        using var window = Opened();
        var panel = window.Get(form => form.Panels.Model);
        Assert.Equal((0, true), window.Get(form => (panel.Models.SelectedIndex - 1, panel[Command.ShowModel].IsPressed)));
        Assert.Equal((true, true, true), window.Get(form => (panel[Command.LoadModel].Enabled, panel[Command.RemoveModel].Enabled, panel[Command.OuterParent].Enabled)));
        Push(window, _ => panel[Command.ShowModel]);
        Push(window, _ => panel[Command.AdditiveModel]);
        var hadShadow = Document(window).Models[0].HasSelfShadow;
        Push(window, _ => panel[Command.ModelShadow]);
        var ik = window.Get(_ => panel.Iks.Items.Cast<string>().ToList().IndexOf(RigModel.Legs[1].Ik));
        Pick(window, _ => panel.Iks, RigModel.Legs[1].Ik);
        Assert.Equal((true, false), window.Get(_ => (panel[Command.IkOn].IsPressed, panel[Command.IkOff].IsPressed)));
        Push(window, _ => panel[Command.IkOff]);
        var model = Document(window).Models[0];
        Assert.Equal((false, true, !hadShadow, false), (model.IsVisible, model.IsAdditive, model.HasSelfShadow, model.Now.Ik[ik]));
        Assert.Equal((false, true, false), window.Get(_ => (panel[Command.ShowModel].IsPressed, panel[Command.AdditiveModel].IsPressed, panel[Command.IkOn].IsPressed)));
        Assert.Equal(Texts.SwitchingIk, Steps(window).Undo);

        window.Press(form => form.Picture, Keys.Right);
        Push(window, _ => panel[Command.ShowModel]);
        Push(window, _ => panel[Command.ShowModel]);
        Push(window, _ => panel[Command.IkOff]);
        Push(window, _ => panel[Command.RegisterDisplay]);
        var key = Document(window).Models[0].Display[^1];
        Assert.Equal((1, true, false, true), (key.Frame, key.IsVisible, key.Ik[ik], key.IsSelected));
        Assert.Equal(Texts.RegisteringDisplay, Steps(window).Undo);

        Pick(window, _ => panel.Models, Texts.CameraMode);
        Assert.True(Document(window).View.IsEditingCamera);
        Assert.False(window.Get(_ => panel[Command.ShowModel].Enabled));
        Pick(window, _ => panel.Models, "確認用の骨組み");
        Assert.False(Document(window).View.IsEditingCamera);
    }

    /// <summary>Each part has its own expressions, its button registers the shown one alone, and which one is shown is in the project.</summary>
    [Fact]
    public void MorphPanel_ChoosesAndRegisters()
    {
        using var window = Opened();
        MorphPart Part(MainForm form) => form.Panels.Morph[Command.RegisterOtherMorph];
        Assert.Equal((3, 0), window.Get(form => (Part(form).Names.Items.Count, form.Panels.Morph[Command.RegisterEyes].Names.Items.Count)));
        Pick(window, form => Part(form).Names, RigModel.BoneMorph);
        Push(window, form => Part(form).After);
        Assert.Equal((RigModel.GroupMorph, 1), (window.Get(form => Part(form).Names.Text), Document(window).Models[0].Panel.SelectedMorphs[3]));
        Assert.Equal("a.pmm - FacetStage", Title(window));
        Enter(window, form => Part(form).Box, "0.5");
        window.Press(form => form.Picture, Keys.Up);
        Push(window, form => Part(form).Register);
        Assert.Equal([1, 1, 1], Document(window).Models[0].Morphs.Select(m => m.Length));
        Assert.Equal(0.5f, Document(window).Models[0].Morphs[1][0].Weight);
        Push(window, form => Part(form).After);
        Assert.False(window.Get(form => Part(form).After.Enabled));
        Push(window, form => Part(form).Before);
        Assert.Equal("0.500", window.Get(form => Part(form).Box.Text));
        window.Run(Command.ResetMorphs);
        Assert.Equal((0, Texts.ResettingMorphs), (Weight(window, 1), Steps(window).Undo));
    }

    /// <summary>A pose goes from one frame to another; A chooses all, S what is not registered; 初期化 puts the bones back.</summary>
    [Fact]
    public void BonePanel_CopiesAndResets()
    {
        using var window = Opened();
        Assert.False(window.Get(form => form.Panels.Bone[Command.PastePose].Enabled));
        Choose(window, RigModel.SourceParent, RigModel.Fixed);
        Enter(window, form => form.Values.Place[2], "4");
        Push(window, form => form.Panels.Bone[Command.CopyPose]);
        window.Press(form => form.Picture, Keys.Right);
        Assert.Equal(Vector3.Zero, Now(window, RigModel.SourceParent).Move);
        window.Press(form => form.Picture, Keys.A);
        Assert.True(Chosen(window).Length > 20);
        Push(window, form => form.Panels.Bone[Command.PastePose]);
        Assert.Equal((new Vector3(0, 0, 4), Texts.PastingPose.ToString()), (Now(window, RigModel.SourceParent).Move, Steps(window).Undo));
        Assert.Equal([RigModel.Fixed, RigModel.SourceParent], Chosen(window));
        window.Press(form => form.Picture, Keys.A);
        window.Press(form => form.Picture, Keys.S);
        Assert.Equal([RigModel.Fixed, RigModel.SourceParent], Chosen(window));
        Push(window, form => form.Panels.Bone[Command.ResetBones]);
        Assert.Equal(Vector3.Zero, Now(window, RigModel.SourceParent).Move);
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Empty(Document(window).Models[0].Now.Bones.Where(b => b.IsEdited));

        // Up and down go through the rows of the timeline.
        window.Do(form => form.Editor.Select(d => d.Models[0].Panel.OpenFrames is var open ? WithModel(d, 0, m => m with { Panel = m.Panel with { OpenFrames = [.. open.Select(_ => true)] } }) : d));
        Choose(window, RigModel.SourceParent);
        window.Press(form => form.Picture, Keys.Down);
        Assert.Equal([RigModel.Source], Chosen(window));
        window.Press(form => form.Picture, Keys.Up);
        window.Press(form => form.Picture, Keys.Up);
        Assert.Equal(["軸固定の先"], Chosen(window));
    }

    /// <summary>With 自動設定 off a key is straight, and with it on again it is not; the switch and its key show the same. 物理 goes the same way.</summary>
    [Fact]
    public void Switches_AreUsedAndShown()
    {
        using var window = Opened();
        Assert.Equal((true, true), Shown());
        Choose(window, "全ての親");
        window.Press(form => form.Picture, Keys.OemCloseBrackets);
        Assert.Equal((false, true), Shown());
        window.Press(form => form.Picture, Keys.Right);
        Enter(window, form => form.Values.Place[0], "5");
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Equal(new KeyCurve(20, 20, 107, 107), KeyCurves.Of(Document(window).Models[0].Bones[0][1], BoneCurve.X));
        window.Press(form => form.Picture, Keys.OemCloseBrackets);
        window.Press(form => form.Picture, Keys.Enter);
        Assert.NotEqual(new KeyCurve(20, 20, 107, 107), KeyCurves.Of(Document(window).Models[0].Bones[0][1], BoneCurve.X));
        Push(window, form => form.Panels.Bone[Command.WithPhysics]);
        Assert.Equal((true, false), Shown());

        // A project has no place for them: they stay as the user has them.
        window.Dialogs.Save = SaveAnswer.Discard;
        window.Open(ProjectPlayTests.Write(_folder, "b"));
        Assert.Equal((true, false), Shown());

        (bool, bool) Shown() => window.Get(form => (form.Panels.Curve[Command.AutomaticCurves].IsPressed, form.Panels.Bone[Command.WithPhysics].IsPressed));
    }

    /// <summary>The way of whoever tries the program for the first time, with a project that comes with MMD, all of it in the window.</summary>
    [Fact]
    public void WholeWay_OfAFirstTrial()
    {
        var file = _folder.Write("練習.pmm", File.ReadAllBytes(ProjectFiles.PathOf("sample1")));
        var saved = Path.Combine(_folder.Path, "できあがり.pmm");
        using var window = Opened(file, PmmFiles.Recording);
        var before = Document(window);
        Assert.All(before.Models, m => Assert.NotNull(m.Data));

        // An arm is chosen and turned in the picture, and registered.
        const string arm = "左腕";
        Pick(window, form => form.Panels.Model.Models, before.Models.Single(m => m.Name.Text.Contains("ミク", StringComparison.Ordinal)).Name.Text);
        window.WaitForPictures(3);
        Click(window, Seen(window, arm));
        Assert.Equal([arm], Chosen(window));

        // To choose something is no step, so the way back leads here.
        before = Document(window);
        Push(window, form => form.Panels.Bone[Command.TurnBones]);
        window.WaitForPictures(3);
        var still = Now(window, arm).Turn;
        Drag(window, Seen(window, arm) + new Size((int)(PictureHandles.Ring * Scale(window)), 0), new Size(0, 50));
        var turned = Now(window, arm).Turn;
        Assert.NotEqual(still, turned);
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Equal(turned, KeyAt(0).Turn);

        // Elsewhere a number is typed, the bone registered, and the curve of the new key changed.
        const int frame = 7;
        for (var i = 0; i < frame; i++)
        {
            window.Press(form => form.Picture, Keys.Right);
        }

        Enter(window, form => form.Values.Angle[2], "33.5");
        PressThere(window, Keys.Enter);
        Assert.InRange(MathF.Abs(BoneAngles.Of(KeyAt(frame).Turn).Z - 33.5f), 0, 0.001f);
        Pick(window, form => form.Panels.Curve.Targets, "回　転");
        DragPoint(window, 1, null);
        Assert.Equal((127, 127), (KeyCurves.Of(KeyAt(frame), BoneCurve.Rotation).X2, KeyCurves.Of(KeyAt(frame), BoneCurve.Rotation).Y2));

        // The mouth is opened with its slider and registered with its own button.
        MorphPart Lips(MainForm form) => form.Panels.Morph[Command.RegisterLips];
        Pick(window, form => Lips(form).Names, "あ");
        var wide = window.Get(form => Lips(form).Slider.Width);
        window.Mouse(form => Lips(form).Slider, TimelineHand.LeftDown, LeftHeld, wide / 5);
        window.Mouse(form => Lips(form).Slider, TimelineHand.MouseMove, LeftHeld, wide * 3 / 4);
        window.Mouse(form => Lips(form).Slider, TimelineHand.LeftUp, 0, wide * 3 / 4);
        Push(window, form => Lips(form).Register);
        var mouth = Miku(before).MorphNames.Select(n => n.Text).ToList().IndexOf("あ");
        Assert.InRange(Miku(Document(window)).Morphs[mouth].Single(m => m.Frame == frame).Weight, 0.6f, 0.9f);

        // All of it back, and all of it again.
        var after = Document(window);
        List<string?> steps = [];
        while (Steps(window).Undo is { } name)
        {
            steps.Add(name);
            window.Press(form => form.Picture, Keys.Control | Keys.Z);
        }

        Assert.Equal(7, steps.Count);
        Assert.Equal("練習.pmm - FacetStage", Title(window));
        Assert.Empty(EditRuleTests.Differences(before, Document(window)));
        for (var i = 0; i < steps.Count; i++)
        {
            window.Press(form => form.Picture, Keys.Control | Keys.Y);
        }

        Assert.Null(Steps(window).Redo);
        Assert.Empty(EditRuleTests.Differences(after, Document(window)));

        window.Dialogs.SaveAs = saved;
        window.Run(Command.SaveAs);
        Assert.Equal("できあがり.pmm - FacetStage", Title(window));
        window.Open(saved);

        // The old project names its files on the PC of whoever made it; saved, they are named where they were found.
        Assert.Equal("", string.Join("\n", EditRuleTests.Differences(after, Document(window)).Where(d => !d.EndsWith(" 場所", StringComparison.Ordinal))));
        Assert.Equal(File.ReadAllBytes(ProjectFiles.PathOf("sample1")), File.ReadAllBytes(file));
        Assert.False(window.HasFocus);

        PmmBoneKey KeyAt(int at) => Miku(Document(window)).Bones[Miku(before).BoneNames.Select(n => n.Text).ToList().IndexOf(arm)].Single(k => k.Frame == at);

        static PmmModel Miku(PmmDocument document) => document.Models[document.View.SelectedModel];
    }

    /// <summary>A hidden bone is chosen before one that is seen: the handles are at that one, and it is dragged there.</summary>
    [Fact]
    public void Handles_InAMixedSelection()
    {
        using var window = Opened();
        window.Do(form => form.Editor.Edit!.Document.Models[0].Data!.Bones.Single(b => b.Name == RigModel.Fixed).Flags &= ~BoneFlags.Visible);
        window.Run(Command.MoveBones);
        Choose(window, RigModel.Fixed, RigModel.SourceParent);
        window.WaitForPictures(3);
        Drag(window, Seen(window, RigModel.SourceParent), new Size(-40, 30));
        Assert.True(Now(window, RigModel.SourceParent).Move is { X: < 0, Y: < 0 });
        Assert.Equal(Vector3.Zero, Now(window, RigModel.Fixed).Move);
    }

    /// <summary>The switch at the lower right decides about which axes a bone turns that is turned already.</summary>
    [Fact]
    public void LocalOrGlobal_DecidesTheAxis()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        Enter(window, form => form.Values.Angle[0], "60");
        window.WaitForPictures(3);
        var start = Now(window, RigModel.SourceParent).Turn;
        var (local, _) = Turned();
        window.Do(form => form.Commands.Run(Command.LocalOrGlobal));
        var (global, angle) = Turned();
        BoneModels.Near(Vector3.UnitY, global);
        BoneModels.Near(Vector3.Transform(Vector3.UnitY, start), local);
        Assert.InRange(angle, 0.3f, 0.5f);

        // The axis of the model about which it went on, and how far.
        (Vector3 Axis, float Angle) Turned()
        {
            Drag(window, Icon(window, DragAxis.TurnY), new Size(0, -(int)(40 * Scale(window))));
            var more = Now(window, RigModel.SourceParent).Turn * Quaternion.Inverse(start);
            window.Run(Command.Undo);
            window.WaitForPictures(3);
            return (Vector3.Normalize(new Vector3(more.X, more.Y, more.Z)), 2 * MathF.Acos(more.W));
        }
    }

    /// <summary>The wheel, a drag that is taken back, and the wheel again, all within a second: that is a new step, and what redo offers is never less than there was.</summary>
    [Fact]
    public void Wheel_AfterAnUndo_IsANewStep()
    {
        using var window = Opened(clock: new HandClock());
        window.Run(Command.SwitchMode);
        window.WaitForPictures(3);
        var start = Far();
        Turn();
        Drag(window, new Point(60, 60), new Size(20, 0), RightDown, RightHeld);
        window.Run(Command.Undo);
        Assert.Equal(Texts.MovingCamera, Steps(window).Redo);
        Turn();
        Assert.Equal((start - 12, null), (Far(), Steps(window).Redo));
        window.Run(Command.Undo);
        Assert.Equal(start - 6, Far());
        window.Run(Command.Redo);
        Assert.Equal(start - 12, Far());

        float Far() => Document(window).CameraNow.Eye.Z;

        void Turn() => window.Do(form => PlayerWindow.Send(Message.Create(form.Picture.Handle, 0x20A, -120 << 16, 0)));
    }

    /// <summary>What the wheel did last keeps no project that is closed.</summary>
    [Fact]
    public void Wheel_LetsAnOldProjectGo()
    {
        using var window = Opened();
        window.Run(Command.SwitchMode);
        window.WaitForPictures(3);
        window.Do(form => PlayerWindow.Send(Message.Create(form.Picture.Handle, 0x20A, -120 << 16, 0)));
        var old = SessionOf(window);
        window.Run(Command.Save);
        window.Open(ProjectPlayTests.Write(_folder, "b"));
        window.WaitForPictures(5);
        for (var i = 0; i < 20 && old.IsAlive; i++)
        {
            window.Do(_ => { });
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(old.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference SessionOf(PlayerWindow window) => new(window.Get(form => form.Editor.Edit));
    }

    /// <summary>Without perspective too an axis is seen as far as it lies before the camera, however near that is.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Axes_AreSeenFromNear(bool isFlat)
    {
        using var window = Opened();
        window.Do(form => form.Editor.Do("x", d => d with
        {
            Settings = d.Settings with { ShowsAxes = true },
            CameraNow = d.CameraNow with { IsPerspectiveOff = isFlat, Position = default, Angle = new Vector3(0, 0.7f, 0), Eye = new Vector3(0, 0, -20) },
        }));
        window.WaitForPictures(5);
        Assert.Equal(!isFlat, window.Session.Pose!.Camera.IsPerspective);
        Assert.Equal(5, PictureOverlay.Make(window.Session.Pose, new PictureLook(null, BoneMode.Select, DragSpace.Local, 1, PicturePart.None, null, false, null)).Shapes.Length);
    }
}
