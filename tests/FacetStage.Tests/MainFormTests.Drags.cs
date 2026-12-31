using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <content>Drags in the picture from their beginning to their end: each handle, what the view does meanwhile, and what is left of a drag that comes back.</content>
public sealed partial class MainFormTests
{
    /// <summary>Goes on at once when it is asked to.</summary>
    internal sealed class HandClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Volatile.Read(ref _now);

        public void Pass(int milliseconds) => Interlocked.Add(ref _now, milliseconds);
    }

    /// <summary>Another scaling of Windows, for the window alone.</summary>
    internal static void Rescale(PlayerWindow window, int percent)
    {
        window.Do(form => form.Rescale(percent * 96 / 100));
        window.WaitForPictures(3);
    }

    private static Point Icon(PlayerWindow window, DragAxis axis, float scale) => window.Get(form =>
    {
        var icon = PictureHandles.IconOf(axis, form.Picture.ClientSize, scale);
        return new Point((int)(icon.Left + (icon.Width / 2)), (int)(icon.Top + (icon.Height / 2)));
    });

    /// <summary>Whoever drags with Shift, Ctrl or Alt still holds it when he presses Esc.</summary>
    [Theory]
    [InlineData(Keys.None)]
    [InlineData(Keys.Shift)]
    [InlineData(Keys.Control)]
    [InlineData(Keys.Alt)]
    [InlineData(Keys.Shift | Keys.Control)]
    public void Drags_AreGivenUp_WhateverIsHeld(Keys held)
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        Click(window, Seen(window, RigModel.SourceParent));
        var before = PanelTests.Document(window);
        void Escape() => window.Press(form => form.Picture, Keys.Escape | held);

        var icon = Icon(window, DragAxis.MoveY);
        Hand(window, TimelineHand.LeftDown, icon, LeftHeld);
        Hand(window, TimelineHand.MouseMove, icon + new Size(0, 50), LeftHeld);
        Assert.NotEqual(Vector3.Zero, Now(window, RigModel.SourceParent).Move);
        Escape();
        Hand(window, TimelineHand.MouseMove, icon + new Size(0, 90), LeftHeld);
        Hand(window, TimelineHand.LeftUp, icon + new Size(0, 90));
        NothingWasDone();

        FrameSlider Slider(MainForm form) => form.Panels.Morph[Command.RegisterOtherMorph].Slider;
        PanelTests.Pick(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Names, RigModel.BoneMorph);
        before = PanelTests.Document(window);
        var wide = window.Get(form => Slider(form).Width);
        window.Mouse(Slider, TimelineHand.LeftDown, LeftHeld, wide / 2);
        Assert.NotEqual(0, PanelTests.Document(window).Models[0].Now.Morphs[0]);
        Escape();
        window.Mouse(Slider, TimelineHand.MouseMove, LeftHeld, wide / 4);
        window.Mouse(Slider, TimelineHand.LeftUp, 0, wide / 4);
        NothingWasDone();

        window.Do(form => form.Side.Timeline.View.FirstFrame = 8995);
        Click(window, view => Cell(view, 0, 9000));
        before = PanelTests.Document(window);
        Mouse(window, TimelineHand.LeftDown, view => Cell(view, 0, 9000));
        Mouse(window, TimelineHand.MouseMove, view => Cell(view, 0, 8998));
        Assert.True(window.Get(form => form.Side.Timeline.View.IsDragging));
        Escape();
        Mouse(window, TimelineHand.LeftUp, view => Cell(view, 0, 8998));
        NothingWasDone();

        var width = window.Get(form => form.Side.Width);
        Drag(window, TimelineHand.LeftDown, 2);
        Drag(window, TimelineHand.MouseMove, 90);
        Assert.NotEqual(width, window.Get(form => form.Side.Width));
        Escape();
        Assert.Equal((width, false), window.Get(form => (form.Side.Width, form.Grip.IsDragging)));

        void NothingWasDone()
        {
            Assert.Same(before, PanelTests.Document(window));
            Assert.Equal((null, null, "a.pmm - FacetStage"), Steps(window));
            Assert.Empty(window.WrongButtons);
        }
    }

    /// <summary>With nothing dragged Esc means something only when it is pressed alone.</summary>
    [Fact]
    public void Escape_WithShift_MeansNothingElse()
    {
        using var window = Opened(Project());
        PanelTests.Type(window, form => form.Values.Place[0], "7");
        window.Press(form => form.Values.Place[0], Keys.Shift | Keys.Escape);
        Assert.True(window.Get(form => form.Values.Place[0].IsTyped));
        window.Press(form => form.Values.Place[0], Keys.Escape);
        Assert.False(window.Get(form => form.Values.Place[0].IsTyped));

        window.Run(Command.PlaybackOnly);
        window.Press(form => form.Picture, Keys.Shift | Keys.Escape);
        Assert.False(window.Get(form => form.Panels.Visible));
        window.Press(form => form.Picture, Keys.Escape);
        Assert.True(window.Get(form => form.Panels.Visible));
    }

    /// <summary>While something is dragged no file can come, so the buttons for that are grey; they must not wait for the next edit when it has ended, however it did.</summary>
    [Fact]
    public void Buttons_CanBeUsed_AsSoonAsADragHasEnded()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        Click(window, Seen(window, RigModel.SourceParent));
        var icon = Icon(window, DragAxis.MoveY);
        Ends(() => Hand(window, TimelineHand.LeftUp, icon));
        Ends(() => window.Press(form => form.Picture, Keys.Escape));
        Ends(() => window.Do(form => form.Picture.Capture = false));

        FrameSlider Slider(MainForm form) => form.Panels.Morph[Command.RegisterOtherMorph].Slider;
        PanelTests.Pick(window, form => form.Panels.Morph[Command.RegisterOtherMorph].Names, RigModel.BoneMorph);
        var wide = window.Get(form => Slider(form).Width);
        foreach (var isKept in new[] { true, false })
        {
            window.Mouse(Slider, TimelineHand.LeftDown, LeftHeld, wide / (isKept ? 2 : 4));
            Assert.False(CanLoad());
            if (!isKept)
            {
                window.Press(form => form.Picture, Keys.Escape);
                Usable();
            }

            window.Mouse(Slider, TimelineHand.LeftUp, 0, wide / 2);
            Usable();
        }

        // The wheel is let go with each notch, and goes on with the next one.
        window.Do(form => form.Editor.WorkOn(null));
        window.WaitForPictures(3);
        for (var i = 0; i < 2; i++)
        {
            window.Do(form => PlayerWindow.Send(Message.Create(form.Picture.Handle, Wheel, -120 << 16, 0)));
            Assert.Equal(Texts.MovingCamera, Steps(window).Undo);
            Usable();
        }

        void Ends(Action end)
        {
            Hand(window, TimelineHand.LeftDown, icon, LeftHeld);
            Hand(window, TimelineHand.MouseMove, icon + new Size(0, 50), LeftHeld);
            Assert.False(CanLoad());
            end();
            Usable();
        }

        bool CanLoad() => window.Get(form => form.Commands.CanRun(Command.LoadModel));

        void Usable()
        {
            Assert.True(CanLoad());
            Assert.True(window.Get(form => form.Commands.CanRun(Command.ExportFilm) && form.Commands.CanRun(Command.ExportPicture)));
            Assert.Empty(window.WrongButtons);
        }
    }

    private static Camera Present(PlayerWindow window)
    {
        window.WaitForPictures(3);
        return window.Session.Pose!.Camera;
    }

    internal static (string? Undo, string? Redo, string Title) Steps(PlayerWindow window) => window.Get(form => (form.Editor.Edit!.UndoName, form.Editor.Edit.RedoName, form.Text));

    /// <summary>
    /// The camera looks along Z, so right is X, up is Y and into the picture is Z. Each way goes to the side too, which only the circle and the ring may heed. The signs are those that
    /// the recordings mouse_free and mouse_local show.
    /// </summary>
    [Theory]
    [InlineData("Circle")]
    [InlineData("RedArrow")]
    [InlineData("GreenArrow")]
    [InlineData("RedBar")]
    [InlineData("BlueBar")]
    [InlineData("Ring")]
    public void Handle_DoesWhatItShows(string part)
    {
        using var window = Opened(Project());
        Rescale(window, 125);
        const float scale = 1.25f;
        window.Run(part is "Circle" or "RedArrow" or "GreenArrow" ? Command.MoveBones : Command.TurnBones);
        var middle = Seen(window, RigModel.SourceParent);
        Click(window, middle);
        var beside = part switch
        {
            "RedArrow" => new Size((int)(45 * scale), 0),
            "GreenArrow" => new Size(0, -(int)(45 * scale)),
            "RedBar" => new Size(0, -(int)(25 * scale)),
            "BlueBar" => new Size((int)(25 * scale), 0),
            "Ring" => new Size((int)(41 * scale), 0),
            _ => default,
        };
        var units = 2 * MathF.Tan(MathF.PI / 12) * 45 / window.Get(form => form.Picture.ClientSize.Height);
        Drag(window, middle + beside, new Size(30, -20));

        var (move, turn) = part switch
        {
            "Circle" => (new Vector3(30, 20, 0) * units, Quaternion.Identity),
            "RedArrow" => (new Vector3(30, 0, 0) * units, Quaternion.Identity),
            "GreenArrow" => (new Vector3(0, 20, 0) * units, Quaternion.Identity),
            "RedBar" => (Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 20 / scale * 0.01f)),
            "BlueBar" => (Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -30 / scale * 0.01f)),
            _ => (Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(20, beside.Width + 30))),
        };
        var now = Now(window, RigModel.SourceParent);
        BoneModels.Near(move, now.Move, 0.001f);

        // The bone lies between two pixels, which the angle of the ring sees.
        Assert.InRange((now.Turn - turn).Length(), 0, part == "Ring" ? 0.01f : 1e-5f);
        Assert.Equal(part is "Circle" or "RedArrow" or "GreenArrow" ? Texts.MovingBones : Texts.TurningBones, Steps(window).Undo);
    }

    /// <summary>Recorded in mouse_free: neither the middle of the ring, nor a bar pulled across, nor an icon pulled to the side does anything.</summary>
    [Fact]
    public void Handle_PulledTheWrongWay_DoesNothing()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        window.Run(Command.TurnBones);
        var middle = Seen(window, RigModel.SourceParent);
        Click(window, middle);
        var scale = Scale(window);
        Drag(window, middle, new Size(40, -30));
        Drag(window, middle + new Size(0, -(int)(25 * scale)), new Size(40, 0));
        Drag(window, middle + new Size((int)(25 * scale), 0), new Size(0, -40));
        Drag(window, Icon(window, DragAxis.TurnZ), new Size(-60, 0));
        Assert.Equal(Quaternion.Identity, Now(window, RigModel.SourceParent).Turn);
        Assert.Equal((null, null, "a.pmm - FacetStage"), Steps(window));
    }

    [Theory]
    [InlineData("TurnBones", "Icon")]
    [InlineData("MoveBones", "Circle")]
    [InlineData("SelectBox", "Box")]
    public void View_StandsStillWhileSomethingIsDragged(string mode, string what)
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        window.Run(Enum.Parse<Command>(mode));
        Click(window, Seen(window, RigModel.Fixed));
        window.Do(form => form.Editor.Select(d => KeySelection.Bones(d, 0, [d.Models[0].BoneNames.Select(n => n.Text).ToList().IndexOf(RigModel.SourceParent)], SelectMode.Only)));
        window.Run(Command.LookAtBone);
        var before = Present(window);
        BoneModels.Near(new Vector3(0, 17, 0), before.Target);

        var bone = Seen(window, RigModel.SourceParent);
        var from = what switch { "Icon" => Icon(window, DragAxis.TurnX), "Circle" => bone, _ => bone - new Size(9, 9) };
        var way = what == "Box" ? new Size(18, 18) : new Size(30, -40);
        Hand(window, TimelineHand.LeftDown, from, LeftHeld);
        Assert.Equal(before.View, Present(window).View);
        Hand(window, TimelineHand.MouseMove, from + way, LeftHeld);
        Assert.Equal(before.View, Present(window).View);
        if (what == "Circle")
        {
            // Under the mouse, as the picture stands.
            Assert.InRange((new Vector2(from.X + 30, from.Y - 40) - new Vector2(Seen(window, RigModel.SourceParent).X, Seen(window, RigModel.SourceParent).Y)).Length(), 0, 1.5f);
        }

        Hand(window, TimelineHand.LeftUp, from + way);
        if (what == "Box")
        {
            Assert.Contains(RigModel.SourceParent, Chosen(window));
            Assert.DoesNotContain(RigModel.Fixed, Chosen(window));
        }

        // Then it follows again.
        window.WaitForPictures(3);
        var place = window.Session.Pose!.Models[0].Worlds[Array.FindIndex(window.Session.Pose.Models[0].Data.Bones, b => b.Name == RigModel.SourceParent)].Translation;
        BoneModels.Near(place, Present(window).Target);
        Assert.True(window.Get(form => form.Panels.View.LooksAtBone));
    }

    [Theory]
    [InlineData(RightDown, RightHeld, true)]
    [InlineData(MiddleDown, MiddleHeld, true)]
    [InlineData(RightDown, RightHeld, false)]
    [InlineData(MiddleDown, MiddleHeld, false)]
    public void View_GivenUp_IsAsBefore(int down, int held, bool looksAtBone)
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        Click(window, Seen(window, RigModel.SourceParent));
        if (looksAtBone)
        {
            window.Run(Command.LookAtBone);
        }

        var before = Present(window);
        Hand(window, down, new Point(100, 100), held);
        Assert.Equal(before.View, Present(window).View);
        Hand(window, TimelineHand.MouseMove, new Point(150, 130), held);
        Assert.NotEqual(before.View, Present(window).View);
        window.Press(form => form.Picture, Keys.Escape);
        Hand(window, down + 1, new Point(150, 130));
        Assert.Equal(before.View, Present(window).View);
        Assert.Equal(looksAtBone, window.Get(form => form.Panels.View.LooksAtBone));

        // It still goes with the bone, or with the camera of the project.
        Drag(window, Icon(window, DragAxis.MoveX), new Size(0, -40));
        Assert.Equal(looksAtBone, before.View != Present(window).View);
    }

    /// <summary>A bone that nobody sees in the picture cannot be dragged there, however it was chosen; nor one that the model does not let go.</summary>
    [Theory]
    [InlineData(BoneFlags.Visible)]
    [InlineData(BoneFlags.Operable)]
    [InlineData(BoneFlags.Movable | BoneFlags.Rotatable)]
    public void Picture_DragsOnlyWhatMayBeDragged(BoneFlags missing)
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        window.Do(form => form.Editor.Edit!.Document.Models[0].Data!.Bones.Single(b => b.Name == RigModel.SourceParent).Flags &= ~missing);
        Choose(RigModel.SourceParent);
        foreach (var axis in new[] { DragAxis.MoveY, DragAxis.TurnY })
        {
            Drag(window, Icon(window, axis), new Size(0, -40));
        }

        foreach (var mode in new[] { Command.MoveBones, Command.TurnBones })
        {
            window.Run(mode);
            window.WaitForPictures(3);
Drag(window, Seen(window, RigModel.SourceParent), new Size(20, 30));
        }

        var bone = Now(window, RigModel.SourceParent);
        Assert.Equal((Vector3.Zero, Quaternion.Identity, false), (bone.Move, bone.Turn, bone.IsEdited));
        Assert.Null(Steps(window).Undo);

        // With another one that may: that one alone, also when it hangs on the first.
        Choose(RigModel.SourceParent, RigModel.Source);
        Drag(window, Icon(window, DragAxis.MoveY), new Size(0, -40));
        Assert.True(Now(window, RigModel.Source).Move.Y > 0);
        Assert.Equal((Vector3.Zero, false), (Now(window, RigModel.SourceParent).Move, Now(window, RigModel.SourceParent).IsEdited));

        void Choose(params string[] names) => window.Do(form => form.Editor.Select(d => KeySelection.Bones(d, 0,
            [.. d.Models[0].BoneNames.Index().Where(n => names.Contains(n.Item.Text)).Select(n => n.Index)], SelectMode.Only)));
    }

    public static TheoryData<int, int> ScalingsAndKeys => new MatrixTheoryData<int, int>([100, 125, 150, 175, 200], [0, TimelineHand.Shift, TimelineHand.Ctrl]);

    /// <summary>Pixel by pixel there and back: no step, no star, no mark, and what was undone can still be done again.</summary>
    [Theory]
    [MemberData(nameof(ScalingsAndKeys))]
    public void Drag_ThatComesBack_LeavesNothing(int percent, int keys)
    {
        using var window = Opened(Project());

        Rescale(window, percent);

        // Large enough that the arrows are in the picture at 200 % too. Last, so that no other scaling can take that size away again.
        window.Resize(form => form.Size = new Size(1500, 1000));
        window.WaitForPictures(3);
        var scale = percent / 100f;

        // On the left, so that at no scaling a handle lies under the marks at the lower right.
        const string bone = "軸固定の先";
        var middle = Seen(window, bone);
        Click(window, middle);
        Drag(window, Icon(window, DragAxis.MoveX, scale), new Size(0, -10));
        window.Run(Command.Undo);
        window.WaitForPictures(3);
        var before = window.Get(form => form.Editor.Edit!.Document);
        var steps = Steps(window);
        Assert.Equal((null, Texts.MovingBones, "a.pmm - FacetStage"), steps);

        for (var axis = DragAxis.MoveX; axis <= DragAxis.TurnZ; axis++)
        {
            ThereAndBack($"{axis}", Icon(window, axis, scale), TimelineHand.LeftDown, LeftHeld);
        }

        window.Run(Command.MoveBones);
        ThereAndBack("circle", middle, TimelineHand.LeftDown, LeftHeld);
        ThereAndBack("red arrow", middle + new Size((int)(45 * scale), 0), TimelineHand.LeftDown, LeftHeld);
        ThereAndBack("green arrow", middle - new Size(0, (int)(45 * scale)), TimelineHand.LeftDown, LeftHeld);
        window.Run(Command.TurnBones);
        ThereAndBack("ring", middle + new Size((int)(41 * scale), 0), TimelineHand.LeftDown, LeftHeld);
        ThereAndBack("red bar", middle - new Size(0, (int)(25 * scale)), TimelineHand.LeftDown, LeftHeld);
        ThereAndBack("blue bar", middle + new Size((int)(25 * scale), 0), TimelineHand.LeftDown, LeftHeld);

        // The view too: it is the camera of the project again, not one of its own that looks the same.
        ThereAndBack("view turned", new Point(60, 60), RightDown, RightHeld);
        ThereAndBack("view moved", new Point(60, 60), MiddleDown, MiddleHeld);
        window.Run(Command.SwitchMode);
        before = window.Get(form => form.Editor.Edit!.Document);
        ThereAndBack("camera turned", new Point(60, 60), RightDown, RightHeld);
        ThereAndBack("camera moved", new Point(60, 60), MiddleDown, MiddleHeld);

        void ThereAndBack(string what, Point from, int down, int held)
        {
            Hand(window, down, from, held | keys);
            for (var i = 1; i <= 14; i++)
            {
                var far = 7 - Math.Abs(7 - i);
                Hand(window, TimelineHand.MouseMove, from + new Size(far, -far), held | keys);
                if (i == 7 && what[0] != 'v')
                {
                    // It did something on its way.
                    Assert.NotSame(before, window.Get(form => form.Editor.Edit!.Document));
                }
            }

            Hand(window, down + 1, from, keys);
            Assert.True(ReferenceEquals(before, window.Get(form => form.Editor.Edit!.Document)), what);
            Assert.Equal((what, steps), (what, Steps(window)));
            Assert.True(window.Get(form => form.Session.Look!.View is null), what);
        }
    }

    /// <summary>
    /// Nobody has to wait for a picture: what is taken hold of right after a click on a bone, after the choice of a tool, or after another drag is dragged. Here no new picture comes at all.
    /// </summary>
    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    [InlineData(200)]
    public void Drag_BeforeTheNextPicture_IsNotLost(int percent)
    {
        using var window = Opened(Project());
        Rescale(window, percent);
        window.ResizeBeyondTheScreen(1500, 1000);
        window.WaitForPictures(3);
        var arrow = (int)(45 * percent / 100f);
        var middle = Seen(window, RigModel.SourceParent);
        Assert.Equal((null, null, "a.pmm - FacetStage"), Steps(window));
        using (var goesOn = window.Stop())
        {
            try
            {
                Click(window, middle);
                window.Run(Command.MoveBones);
                Drag(window, middle + new Size(arrow, 0), new Size(20, 0));
                var first = Now(window, RigModel.SourceParent).Move;
                Assert.True(first.X > 0.1f, $"{first}");

                // The bone is seen where it was, and so are its handles.
                Drag(window, middle - new Size(0, arrow), new Size(0, -20));
                var second = Now(window, RigModel.SourceParent).Move;
                Assert.True(second.Y > first.Y + 0.1f, $"{first} {second}");
                window.Run(Command.TurnBones);
                Drag(window, middle + new Size((int)(41 * percent / 100f), 0), new Size(0, -20));
                Assert.NotEqual(1, MathF.Abs(Now(window, RigModel.SourceParent).Turn.W), 4);
            }
            finally
            {
                goesOn.Set();
            }
        }

        window.WaitForPictures(3);
    }

    /// <summary>Once around the ring the bone stands as before.</summary>
    [Fact]
    public void Ring_OnceAround_LeavesNothing()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        window.Run(Command.TurnBones);
        var middle = Seen(window, RigModel.SourceParent);
        Click(window, middle);
        var from = middle + new Size((int)(41 * Scale(window)), 0);
        Hand(window, TimelineHand.LeftDown, from, LeftHeld);
        foreach (var (x, y) in new[] { (30, -30), (0, -41), (-30, -30), (-41, 0), (-30, 30), (0, 41), (30, 30) })
        {
            Hand(window, TimelineHand.MouseMove, middle + new Size(x, y), LeftHeld);
        }

        Assert.InRange(2 * MathF.Acos(MathF.Min(1, MathF.Abs(Now(window, RigModel.SourceParent).Turn.W))), 0.7f, 0.9f);
        Hand(window, TimelineHand.MouseMove, from, LeftHeld);
        Hand(window, TimelineHand.LeftUp, from);
        Assert.Equal((null, null, "a.pmm - FacetStage"), Steps(window));
        Assert.False(Now(window, RigModel.SourceParent).IsEdited);
    }

    /// <summary>Who turns the wheel means one way, not a step for each notch.</summary>
    [Fact]
    public void Wheel_OnTheCamera_IsOneStep()
    {
        var clock = new HandClock();
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, _mmd, clock: clock);
        window.Open(Project());
        window.Do(form => form.Editor.Select(d => d with { View = d.View with { IsEditingCamera = true } }));
        window.WaitForPictures(3);
        var start = Far();
        Turn(-1, -1, -1, 1, -1);
        Assert.Equal(start - 18, Far(), 0.001f);
        window.Run(Command.Undo);
        Assert.Equal((start, null, Texts.MovingCamera), (Far(), Steps(window).Undo, Steps(window).Redo));

        // There and back is nothing, and what was undone stays.
        Turn(-1, -1, 1, 1);
        Assert.Equal((start, null, Texts.MovingCamera), (Far(), Steps(window).Undo, Steps(window).Redo));

        // After a while it is a new step, and also when something else was done in between.
        clock.Pass(5000);
        Turn(-1, -1);
        clock.Pass(5000);
        Turn(-1);
        Drag(window, new Point(60, 60), new Size(20, 0), RightDown, RightHeld);
        Turn(-1);
        Assert.Equal(start - 24, Far(), 0.001f);
        foreach (var expected in new[] { start - 18, start - 18, start - 12, start })
        {
            window.Run(Command.Undo);
            Assert.Equal(expected, Far(), 0.001f);
        }

        Assert.Null(Steps(window).Undo);

        float Far() => window.Get(form => form.Editor.Edit!.Document.CameraNow.Eye.Z);

        void Turn(params int[] notches)
        {
            foreach (var notch in notches)
            {
                window.Do(form => PlayerWindow.Send(Message.Create(form.Picture.Handle, Wheel, (notch * 120) << 16, 0)));
                clock.Pass(100);
            }
        }
    }
}
