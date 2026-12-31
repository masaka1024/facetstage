using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.MainFormTests;

namespace FacetStage.Tests;

/// <content>What is half typed in a number box, and what comes next: the mouse, a key, the end of the window. The real focus stays away from the tests, so where it matters they say to what it goes.</content>
public sealed partial class PanelTests
{
    private const int WheelTurned = 0x20A;

    private static MorphPart Rest(MainForm form) => form.Panels.Morph[Command.RegisterOtherMorph];

    /// <summary>The control that would get the keys.</summary>
    private static Control? KeysAt(MainForm form)
    {
        Control? control = form.ActiveControl;
        while (control is ContainerControl { ActiveControl: { } inner } and not NumberBox)
        {
            control = inner;
        }

        return control;
    }

    /// <summary>A key for whoever has the keys now.</summary>
    private static void PressThere(PlayerWindow window, Keys key, char letter = '\0') => window.Press(form => KeysAt(form) ?? form, key, letter);

    private static void MouseOn(PlayerWindow window, Func<MainForm, Control> where, int message, Point at) => window.Do(form =>
        PlayerWindow.Send(Message.Create(where(form).Handle, message, message == TimelineHand.LeftUp ? 0 : LeftHeld, (at.Y << 16) | (at.X & 0xFFFF))));

    private static void Turn(PlayerWindow window, Func<MainForm, Control> where, int notches) => window.Do(form =>
        PlayerWindow.Send(Message.Create(where(form).Handle, WheelTurned, notches * 120 << 16, 0)));

    /// <summary>At frame 0, for a bone that is not registered.</summary>
    private PlayerWindow HalfTyped(string text = "3")
    {
        var window = Opened();
        Pick(window, form => Rest(form).Names, RigModel.BoneMorph);
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], 9000, 9000, SelectMode.Only)));
        Choose(window, RigModel.SourceParent);
        Assert.Single(window.Get(form => form.Panels.Curve.View.Curves));
        Type(window, form => form.Values.Place[0], text);
        Assert.Equal((0f, null), (Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
        return window;
    }

    /// <summary>Whatever the mouse presses: the first that happens is that the number counts, for the bone and at the frame where it was typed.</summary>
    [Theory]
    [InlineData("frame slider")]
    [InlineData("frame slider, wheel")]
    [InlineData("morph slider")]
    [InlineData("list")]
    [InlineData("curve")]
    [InlineData("timeline")]
    [InlineData("timeline, frame")]
    [InlineData("picture")]
    [InlineData("button")]
    [InlineData("other button")]
    [InlineData("other box")]
    [InlineData("frame box")]
    [InlineData("menu")]
    public void HalfTyped_CountsBeforeTheMouse(string what)
    {
        using var window = HalfTyped();
        List<(int Frame, float X)> happened = [];
        window.Do(form => form.Editor.Edit!.Changed += (_, after) =>
            happened.Add((after.Settings.CurrentFrame, after.Models[0].Now.Bones[after.Models[0].BoneNames.Select(n => n.Text).ToList().IndexOf(RigModel.SourceParent)].Move.X)));
        switch (what)
        {
            case "frame slider":
                MouseOn(window, form => form.Bar.Slider, TimelineHand.LeftDown, new Point(120, 8));
                break;
            case "frame slider, wheel":
                Turn(window, form => form.Bar.Slider, 1);
                break;
            case "morph slider":
                MouseOn(window, form => Rest(form).Slider, TimelineHand.LeftDown, new Point(60, 8));
                break;
            case "list":
                // Not the left button: the list would open on the screen.
                MouseOn(window, form => form.Panels.Model.Models, RightDown, new Point(5, 5));
                break;
            case "curve":
                MouseOn(window, form => form.Panels.Curve.View, TimelineHand.LeftDown, window.Get(form => form.Panels.Curve.View.PlaceOf(form.Panels.Curve.View.Curves[0], 0)));
                break;
            case "timeline":
                MouseOn(window, form => form.Side.Timeline.View, TimelineHand.LeftDown, window.Get(form => form.Side.Timeline.View.Places.CellOf(1, form.Side.Timeline.View.FirstFrame + 2).Location + new Size(2, 2)));
                break;
            case "timeline, frame":
                MouseOn(window, form => form.Side.Timeline.View, TimelineHand.LeftDown, new Point(window.Get(form => form.Side.Timeline.View.Places.CellOf(0, form.Side.Timeline.View.FirstFrame + 5).Left + 2), 1));
                break;
            case "picture":
                MouseOn(window, form => form.Picture, TimelineHand.LeftDown, new Point(20, 20));
                break;
            case "button":
                MouseOn(window, form => form.Panels.Bone[Command.SelectAllBones], TimelineHand.LeftDown, new Point(5, 5));
                break;
            case "other button":
                MouseOn(window, form => Rest(form).After, TimelineHand.LeftDown, new Point(5, 5));
                break;
            case "other box":
                MouseOn(window, form => form.Values.Angle[1], TimelineHand.LeftDown, new Point(5, 5));
                break;
            case "frame box":
                MouseOn(window, form => form.Bar.FrameBox.Controls.OfType<TextBox>().Single(), TimelineHand.LeftDown, new Point(5, 5));
                break;
            case "menu":
                MouseOn(window, form => form.Menu, RightDown, new Point(5, 5));
                break;
        }

        Assert.NotEmpty(window.Get(_ => happened.ToArray()));
        Assert.Equal((0, 3f), window.Get(_ => happened[0]));
        Assert.False(window.Get(form => form.Values.Place[0].IsTyped));
    }

    /// <summary>The same with a press that comes through the queue of the window, as from the real mouse.</summary>
    [Fact]
    public void HalfTyped_CountsBeforeAPressFromTheQueue()
    {
        using var window = HalfTyped();
        window.Post(form => form.Bar.Slider, TimelineHand.LeftDown, LeftHeld, 120, 8);
        window.Post(form => form.Bar.Slider, TimelineHand.LeftUp, 0, 120, 8);
        Assert.True(Document(window).Settings.CurrentFrame > 0);
        window.Run(Command.Undo);
        Assert.Equal((0, 3f, Texts.EnteringNumber.ToString()), (Document(window).Settings.CurrentFrame, Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
    }

    /// <summary>In its own box the mouse only sets the caret.</summary>
    [Fact]
    public void HalfTyped_StaysWhileTheMouseIsInItsBox()
    {
        using var window = HalfTyped("12");
        MouseOn(window, form => form.Values.Place[0], TimelineHand.LeftDown, new Point(5, 5));
        MouseOn(window, form => form.Values.Place[0], TimelineHand.LeftUp, new Point(5, 5));
        Turn(window, form => form.Values.Place[0], 1);
        Assert.Equal(("12", null), (window.Get(form => form.Values.Place[0].Text), Steps(window).Undo));
    }

    /// <summary>The slider goes to its frame, and the number stays at that where it was typed: one step back it is there.</summary>
    [Fact]
    public void HalfTyped_StaysAtItsFrame()
    {
        using var window = HalfTyped();
        var wide = window.Get(form => form.Bar.Slider.Width);
        window.Mouse(form => form.Bar.Slider, TimelineHand.LeftDown, LeftHeld, wide / 2);
        window.Do(form => form.ActiveControl = form.Bar.Slider);
        window.Mouse(form => form.Bar.Slider, TimelineHand.LeftUp, 0, wide / 2);
        var frame = Document(window).Settings.CurrentFrame;
        Assert.True(frame > 0);
        Assert.Equal(0, Now(window, RigModel.SourceParent).Move.X);
        window.Run(Command.Undo);
        Assert.Equal((0, 3f, Texts.EnteringNumber.ToString()), (Document(window).Settings.CurrentFrame, Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
        window.Run(Command.Undo);
        Assert.Equal((0f, null), (Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
    }

    /// <summary>A click on the slider or a drag, and before it a number of a bone: two steps, and both stay.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HalfTyped_AndASlider_AreTwoSteps(bool isDragged)
    {
        using var window = HalfTyped();
        var wide = window.Get(form => Rest(form).Slider.Width);
        window.Mouse(form => Rest(form).Slider, TimelineHand.LeftDown, LeftHeld, wide / 4);
        window.Do(form => form.ActiveControl = Rest(form).Slider);
        if (isDragged)
        {
            window.Mouse(form => Rest(form).Slider, TimelineHand.MouseMove, LeftHeld, wide * 3 / 4);
        }

        window.Mouse(form => Rest(form).Slider, TimelineHand.LeftUp, 0, isDragged ? wide * 3 / 4 : wide / 4);
        Assert.InRange(Weight(window), isDragged ? 0.6f : 0.1f, isDragged ? 0.9f : 0.4f);
        Assert.Equal((3f, Texts.ChangingMorph.ToString()), (Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
        window.Run(Command.Undo);
        Assert.Equal((0f, 3f, Texts.EnteringNumber.ToString()), (Weight(window), Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
        window.Run(Command.Undo);
        Assert.Equal((0f, null), (Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
    }

    /// <summary>Pose, register, go on: Enter confirms and lets go of the box, so the next Enter registers, and the arrow and P mean the project. A wrong number is gone, and the keys are free too.</summary>
    [Fact]
    public void Enter_GivesTheKeysBack()
    {
        using var window = HalfTyped("2.5");
        PressThere(window, Keys.Enter);
        Assert.Same(window.Get(form => form.Picture), window.Get(KeysAt));
        Assert.Equal((2.5f, Texts.EnteringNumber.ToString()), (Now(window, RigModel.SourceParent).Move.X, Steps(window).Undo));
        PressThere(window, Keys.Enter);
        var item = Document(window).Models[0].BoneNames.Select(n => n.Text).ToList().IndexOf(RigModel.SourceParent);
        Assert.Equal(2.5f, Document(window).Models[0].Bones[item].Single(k => k.Frame == 0).Move.X);
        Assert.False(Now(window, RigModel.SourceParent).IsEdited);
        PressThere(window, Keys.Right);
        Assert.Equal((1, 2.5f), (Document(window).Settings.CurrentFrame, Now(window, RigModel.SourceParent).Move.X));

        // A wrong one, and none at all.
        Type(window, form => form.Values.Place[0], "1-");
        PressThere(window, Keys.Enter);
        Assert.Equal(("2.500", window.Get(form => form.Picture)), window.Get(form => (form.Values.Place[0].Text, KeysAt(form))));
        Assert.Contains("正しい数ではない", window.Get(form => form.Notice.Message));
        var before = Document(window);
        window.Do(form => form.ActiveControl = form.Values.Angle[2]);
        PressThere(window, Keys.Enter);
        Assert.Equal((window.Get(form => form.Picture), before), (window.Get(KeysAt), Document(window)));

        // The number of an expression.
        Type(window, form => Rest(form).Box, ".25");
        PressThere(window, Keys.Enter);
        Assert.Equal((0.25f, window.Get(form => form.Picture)), (Weight(window), window.Get(KeysAt)));
        Type(window, form => Rest(form).Box, "7");
        PressThere(window, Keys.Enter);
        Assert.Equal((0.25f, "0.250", window.Get(form => form.Picture)), (Weight(window), window.Get(form => Rest(form).Box.Text), window.Get(KeysAt)));

        Type(window, form => form.Values.Place[1], "4");
        PressThere(window, Keys.Enter);
        PressThere(window, Keys.P, 'p');
        Assert.True(window.Playback.IsPlaying);
        Assert.Equal("4.000", window.Get(form => form.Values.Place[1].Text));
        PressThere(window, Keys.P, 'p');
    }

    /// <summary>Tab and Shift+Tab take the number and go from box to box, whose number the next digit replaces.</summary>
    [Fact]
    public void Tab_GoesFromBoxToBox()
    {
        using var window = HalfTyped("1");
        foreach (var (to, typed) in new[] { (1, "2"), (2, "3") })
        {
            PressThere(window, Keys.Tab);
            Assert.True(window.Get(form => KeysAt(form) == form.Values.Place[to] && form.Values.Place[to] is { SelectionLength: 5, TextLength: 5 }));
            PressThere(window, (Keys)typed[0], typed[0]);
        }

        PressThere(window, Keys.Tab);
        Assert.Same(window.Get(form => form.Values.Angle[0]), window.Get(KeysAt));
        Assert.Equal(new Vector3(1, 2, 3), Now(window, RigModel.SourceParent).Move);
        PressThere(window, Keys.Shift | Keys.Tab);
        PressThere(window, Keys.D9, '9');
        PressThere(window, Keys.Shift | Keys.Tab);
        Assert.True(window.Get(form => KeysAt(form) == form.Values.Place[1] && form.Values.Place[1] is { SelectionLength: 5, TextLength: 5 }));
        Assert.Equal(new Vector3(1, 2, 9), Now(window, RigModel.SourceParent).Move);

        // A wrong one keeps the old number, and goes on.
        PressThere(window, Keys.OemMinus, '-');
        PressThere(window, Keys.Tab);
        Assert.Equal(("2.000", window.Get(form => form.Values.Place[2])), window.Get(form => (form.Values.Place[1].Text, KeysAt(form))));
        Assert.Contains("正しい数ではない", window.Get(form => form.Notice.Message));
    }

    /// <summary>
    /// As in the boxes for frames: the click that leads into the box marks the whole number when the button is let go, unless the user has marked something himself. After the tab key a click comes
    /// later, and sets the caret, also when it follows at once.
    /// </summary>
    [Fact]
    public void Click_AfterTabSetsTheCaret()
    {
        using var window = Opened();
        Choose(window, RigModel.SourceParent);
        ValueBox Box(MainForm form) => form.Values.Place[1];
        window.Do(form =>
        {
            form.ActiveControl = Box(form);
            Click(form);
            Assert.Equal("0.000", Box(form).SelectedText);
        });
        window.Do(form =>
        {
            Click(form);
            Assert.Equal("", Box(form).SelectedText);
        });
        window.Do(form =>
        {
            form.ActiveControl = form.Picture;
            form.ActiveControl = Box(form);
            Send(form, TimelineHand.LeftDown);
            Box(form).Select(1, 2);
            Send(form, TimelineHand.LeftUp);
            Assert.Equal(".0", Box(form).SelectedText);
        });

        window.Do(form => form.ActiveControl = form.Values.Place[0]);
        PressThere(window, Keys.Tab);
        window.LetFinish(Box);
        window.Do(form =>
        {
            Assert.Equal((true, "0.000"), (KeysAt(form) == Box(form), Box(form).SelectedText));
            Click(form);
            Assert.Equal("", Box(form).SelectedText);
        });

        var isLetGo = false;
        window.Do(form =>
        {
            Box(form).MouseUp += (_, _) => isLetGo = true;
            form.ActiveControl = form.Picture;
            form.ActiveControl = Box(form);
        });
        window.Post(Box, TimelineHand.LeftDown, LeftHeld, 5, 5);
        window.Post(Box, TimelineHand.LeftUp, 0, 5, 5);
        window.WaitUntil(_ => isLetGo);
        Assert.Equal("", window.Get(form => Box(form).SelectedText));

        static void Click(MainForm form)
        {
            Send(form, TimelineHand.LeftDown);
            Send(form, TimelineHand.LeftUp);
        }

        static void Send(MainForm form, int message) =>
            PlayerWindow.Send(Message.Create(form.Values.Place[1].Handle, message, message == TimelineHand.LeftUp ? 0 : LeftHeld, (5 << 16) | 5));
    }

    /// <summary>The four expressions too.</summary>
    [Fact]
    public void Tab_GoesFromExpressionToExpression()
    {
        using var window = Opened(_folder.Write("練習.pmm", File.ReadAllBytes(ProjectFiles.PathOf("sample1"))), PmmFiles.Recording);
        Pick(window, form => form.Panels.Model.Models, Document(window).Models.Single(m => m.Name.Text.Contains("ミク", StringComparison.Ordinal)).Name.Text);
        Assert.All(window.Get(form => form.Panels.Morph.Parts.Select(part => part.Box.Enabled).ToArray()), Assert.True);
        Type(window, form => form.Panels.Morph.Parts[0].Box, ".5");
        PressThere(window, Keys.Tab);
        Assert.True(window.Get(form => form.Panels.Morph.Parts[1].Box is { SelectionLength: 5 } box && KeysAt(form) == box));
        Assert.Equal((Texts.ChangingMorph.ToString(), "0.500"), (Steps(window).Undo, window.Get(form => form.Panels.Morph.Parts[0].Box.Text)));
        PressThere(window, Keys.Shift | Keys.Tab);
        Assert.Same(window.Get(form => form.Panels.Morph.Parts[0].Box), window.Get(KeysAt));
    }

    /// <summary>Another project or the end of the window: first the number counts, then the question is asked, and 保存 saves it.</summary>
    [Theory]
    [InlineData("close")]
    [InlineData("drop")]
    [InlineData("open")]
    public void HalfTyped_IsAskedAbout(string way)
    {
        var (file, other) = (ProjectPlayTests.Write(_folder, "a"), ProjectPlayTests.Write(_folder, "b"));
        using (var window = Opened(file))
        {
            Choose(window, RigModel.SourceParent);
            window.Dialogs.Save = SaveAnswer.Cancel;
            Type(window, form => form.Values.Place[0], "3");
            Leave(window);
            window.WaitUntil(_ => window.Dialogs.Said.Count == 1);
            Assert.StartsWith("保存しますか", window.Dialogs.Said[0]);
            Assert.Equal((3f, "*a.pmm - FacetStage"), (Now(window, RigModel.SourceParent).Move.X, Title(window)));

            window.Run(Command.Undo);
            Assert.Equal("a.pmm - FacetStage", Title(window));
            window.Dialogs.Save = SaveAnswer.Save;
            Type(window, form => form.Values.Place[0], "4");
            Leave(window);
            if (way == "close")
            {
                window.WaitForEnd();
            }
            else
            {
                window.WaitUntil(form => form.Text == "b.pmm - FacetStage");
            }
        }

        var model = Read(file).Models[0];
        Assert.Equal(4, model.Now.Bones[model.BoneNames.Select(n => n.Text).ToList().IndexOf(RigModel.SourceParent)].Move.X);

        void Leave(PlayerWindow window)
        {
            switch (way)
            {
                case "close":
                    window.Do(form => form.Close());
                    break;
                case "drop":
                    Assert.Equal(DragDropEffects.Copy, window.Drop(other));
                    break;
                default:
                    window.Do(form => _ = form.Open(other));
                    break;
            }
        }
    }

    /// <summary>What Windows ends is in the copy with the number.</summary>
    [Fact]
    public void HalfTyped_IsKeptWhenWindowsEnds()
    {
        using var window = HalfTyped();
        Assert.Equal(1, window.Tell(0x11, 0));
        Assert.Equal(3, InTheCopy().X);
    }

    /// <summary>Just before the automatic copy is written the number counts, and the user can write on as if nothing had been. What is no number yet is left alone, without a word.</summary>
    [Theory]
    [InlineData("3", 3f)]
    [InlineData("-", 0f)]
    public void HalfTyped_IsInTheAutomaticCopy(string typed, float expected)
    {
        var clock = new AutoSaveTests.Clock();
        using var window = Opened(clock: clock);
        Choose(window, RigModel.SourceParent);
        Enter(window, form => form.Values.Place[1], "2");
        Type(window, form => form.Values.Place[0], typed);
        clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(0, Now(window, RigModel.SourceParent).Move.X);
        clock.Advance(TimeSpan.FromSeconds(59));
        window.Do(_ => { });
        Assert.Equal(expected, Now(window, RigModel.SourceParent).Move.X);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new Vector3(expected, 2, 0), InTheCopy());
        Assert.Equal((typed, typed.Length, 0, ""), window.Get(form => (form.Values.Place[0].Text, form.Values.Place[0].SelectionStart, form.Values.Place[0].SelectionLength, form.Notice.Message)));
        PressThere(window, Keys.D5, '5');
        PressThere(window, Keys.Enter);
        Assert.Equal(float.Parse(typed + "5"), Now(window, RigModel.SourceParent).Move.X);
    }

    /// <summary>Where the parent of the source stands in the only automatic copy.</summary>
    private Vector3 InTheCopy()
    {
        var copy = Read(Assert.Single(Directory.GetFiles(Path.Combine(_folder.Path, "設定", "AutoSave"), "*.pmm", SearchOption.AllDirectories))).Models[0];
        return copy.Now.Bones[copy.BoneNames.Select(n => n.Text).ToList().IndexOf(RigModel.SourceParent)].Move;
    }

    /// <summary>A number for one bone never goes to another that is chosen meanwhile.</summary>
    [Fact]
    public void HalfTyped_IsNotForAnotherBone()
    {
        using var window = HalfTyped();
        Choose(window, RigModel.Fixed);
        Assert.Equal("0.000", window.Get(form => form.Values.Place[0].Text));
        window.Do(form => form.ActiveControl = form.Picture);
        Assert.Equal((0f, 0f, null), (Now(window, RigModel.SourceParent).Move.X, Now(window, RigModel.Fixed).Move.X, Steps(window).Undo));
    }

    /// <summary>A weight between two steps of the slider: pulled away and back it is what it was to the last bit, nothing is to be saved, and what was undone can still be done again.</summary>
    [Fact]
    public void Slider_ThereAndBack_IsNothing()
    {
        using var window = Opened();
        Pick(window, form => Rest(form).Names, RigModel.BoneMorph);
        Enter(window, form => Rest(form).Box, "0.33333");
        window.Run(Command.Save);
        window.Run(Command.ResetMorphs);
        window.Run(Command.Undo);
        var (before, steps) = (Document(window), Steps(window));
        Assert.Equal((0.33333f, Texts.ResettingMorphs.ToString(), "a.pmm - FacetStage"), (Weight(window), steps.Redo, steps.Title));

        // At each pixel of the thumb: how Windows rounds the way back depends on it.
        var middle = Enumerable.Range(0, window.Get(form => Rest(form).Slider.Width)).Where(IsOnTheThumb).ToArray();
        Assert.True(middle.Length > 3);
        foreach (var x in middle)
        {
            window.Mouse(form => Rest(form).Slider, TimelineHand.LeftDown, LeftHeld, x);
            window.Mouse(form => Rest(form).Slider, TimelineHand.MouseMove, LeftHeld, x + 40);
            Assert.NotEqual(before, Document(window));
            Assert.Null(Steps(window).Redo);
            window.Mouse(form => Rest(form).Slider, TimelineHand.MouseMove, LeftHeld, x);
            window.Mouse(form => Rest(form).Slider, TimelineHand.LeftUp, 0, x);
            Assert.Same(before, Document(window));
            Assert.Equal(steps, Steps(window));
        }

        // A click there leaves it, too.
        bool IsOnTheThumb(int x)
        {
            window.Mouse(form => Rest(form).Slider, TimelineHand.LeftDown, LeftHeld, x);
            window.Mouse(form => Rest(form).Slider, TimelineHand.LeftUp, 0, x);
            if (ReferenceEquals(before, Document(window)))
            {
                return true;
            }

            window.Run(Command.Undo);
            window.Run(Command.ResetMorphs);
            window.Run(Command.Undo);
            before = Document(window);
            return false;
        }
    }

    /// <summary>The same for a point of the curve.</summary>
    [Fact]
    public void CurvePoint_ThereAndBack_IsNothing()
    {
        using var window = Opened();
        window.Do(form => form.Editor.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, 0, 0)], 9000, 9000, SelectMode.Only)));
        Choose(window, RigModel.SourceParent);
        Enter(window, form => form.Values.Place[0], "1");
        window.Run(Command.Undo);
        var (before, steps) = (Document(window), Steps(window));
        Assert.NotNull(steps.Redo);
        var from = window.Get(form => form.Panels.Curve.View.PlaceOf(form.Panels.Curve.View.Curves[0], 0));
        OnCurve(window, TimelineHand.LeftDown, from);
        OnCurve(window, TimelineHand.MouseMove, from + new Size(20, -10));
        Assert.NotEqual(before, Document(window));
        OnCurve(window, TimelineHand.MouseMove, from);
        OnCurve(window, TimelineHand.LeftUp, from);
        Assert.Same(before, Document(window));
        Assert.Equal(steps, Steps(window));
    }

    /// <summary>The wheel goes to whatever lies below the mouse. Only what the user has chosen before follows it.</summary>
    [Fact]
    public void Wheel_LeavesWhatIsNotChosen()
    {
        using var window = Opened();
        Pick(window, form => Rest(form).Names, RigModel.BoneMorph);
        window.Do(form => form.ActiveControl = form.Picture);
        var before = Document(window);
        Func<MainForm, Control>[] all =
        [
            form => form.Panels.Model.Models, form => form.Panels.Model.Iks, form => Rest(form).Names, form => form.Panels.Curve.Targets, form => Rest(form).Slider, form => form.Bar.Slider,
        ];
        foreach (var where in all)
        {
            var shown = window.Get(form => where(form).Text);
            Turn(window, where, 1);
            Turn(window, where, -1);
            Turn(window, where, -1);
            Assert.Same(before, Document(window));
            Assert.Equal(shown, window.Get(form => where(form).Text));
        }

        window.Do(form => form.ActiveControl = Rest(form).Slider);
        Turn(window, form => Rest(form).Slider, 1);
        Assert.True(Weight(window) > 0);
        window.Do(form => form.ActiveControl = form.Bar.Slider);
        Turn(window, form => form.Bar.Slider, 1);
        Assert.True(Document(window).Settings.CurrentFrame > 0);
    }

    /// <summary>With 自動設定 off the curves of the other keys stay as they are when one is deleted.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Delete_HeedsTheSwitch(bool setsCurves)
    {
        using var window = Opened();
        foreach (var (frame, x) in new[] { (0, "0"), (10, "1"), (20, "5"), (30, "6") })
        {
            window.Do(form => form.Editor.GoTo(frame));
            Choose(window, RigModel.SourceParent);
            Enter(window, form => form.Values.Place[0], x);
            window.Run(Command.Register);
        }

        // Else it has already the curve that it would get.
        ChooseKey(window, RigModel.SourceParent, 30);
        Pick(window, form => form.Panels.Curve.Targets, "すべて");
        Push(window, form => form.Panels.Curve[Command.StraightCurve]);
        if (!setsCurves)
        {
            Push(window, form => form.Panels.Curve[Command.AutomaticCurves]);
        }

        ChooseKey(window, RigModel.SourceParent, 20);
        var before = Document(window);
        var (kept, set) = (KeyEdits.Delete(before, setsCurves: false), KeyEdits.Delete(before, setsCurves: true));
        Assert.NotEmpty(EditRuleTests.Differences(kept, set));
        window.Press(form => form.Picture, Keys.Delete);
        Assert.Empty(EditRuleTests.Differences(setsCurves ? set : kept, Document(window)));
    }

    /// <summary>A bone that turns about one axis alone does so with typed angles too, and the boxes say how it stands.</summary>
    [Fact]
    public void Angle_KeepsToAFixedAxis()
    {
        using var window = Opened();
        Choose(window, RigModel.Fixed);
        for (var axis = 0; axis < 3; axis++)
        {
            Enter(window, form => form.Values.Angle[axis], "-50");
            var turn = Now(window, RigModel.Fixed).Turn;
            Assert.InRange(Vector3.Cross(new Vector3(turn.X, turn.Y, turn.Z), RigModel.Axis).Length(), 0, 1e-6f);
            Assert.Equal(1, turn.Length(), 1e-5f);
            Assert.InRange(MathF.Abs(turn.W), 0, 0.99f);
            BoneModels.Near(BoneAngles.Of(turn), window.Get(form => new Vector3([.. form.Values.Angle.Select(box => float.Parse(box.Text))])), 0.001f);
        }

        // Others are free.
        Choose(window, RigModel.SourceParent);
        Enter(window, form => form.Values.Angle[1], "-50");
        BoneModels.Near(new Vector3(0, -50, 0), BoneAngles.Of(Now(window, RigModel.SourceParent).Turn), 0.001f);
    }
}
