using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <content>The mouse in the picture: bones are chosen, moved and turned there, and the view goes. What amounts MMD has is compared in <see cref="MmdDragTests"/>.</content>
public sealed partial class MainFormTests
{
    internal const int RightDown = 0x204, RightUp = 0x205, MiddleDown = 0x207, MiddleUp = 0x208, Wheel = 0x20A;
    internal const int LeftHeld = 1, RightHeld = 2, MiddleHeld = 0x10;

    internal static void Hand(PlayerWindow window, int message, Point at, int keys = 0) => window.Do(form =>
        PlayerWindow.Send(Message.Create(form.Picture.Handle, message, keys, (at.Y << 16) | (at.X & 0xFFFF))));

    /// <summary>Presses, moves in two steps and lets go.</summary>
    internal static void Drag(PlayerWindow window, Point from, Size way, int down = TimelineHand.LeftDown, int held = LeftHeld, int keys = 0)
    {
        Hand(window, down, from, held | keys);
        Hand(window, TimelineHand.MouseMove, from + (way / 2), held | keys);
        Hand(window, TimelineHand.MouseMove, from + way, held | keys);
        Hand(window, down + 1, from + way, keys);
    }

    /// <summary>Where a bone is in the last picture.</summary>
    internal static Point Seen(PlayerWindow window, string bone) => window.Get(form =>
    {
        var model = form.Session.Pose!.Models.Single(m => m.Index == form.Editor.Edit!.Document.View.SelectedModel);
        var place = BonePicking.InPicture(form.Session.Pose!, model.Worlds[Array.FindIndex(model.Data.Bones, b => b.Name == bone)].Translation)!.Value;
        return new Point((int)MathF.Round(place.X), (int)MathF.Round(place.Y));
    });

    internal static Point Icon(PlayerWindow window, DragAxis axis) => window.Get(form =>
    {
        var icon = PictureHandles.IconOf(axis, form.Picture.ClientSize, form.DeviceDpi / 96f);
        return new Point((int)(icon.Left + (icon.Width / 2)), (int)(icon.Top + (icon.Height / 2)));
    });

    internal static PmmBoneNow Now(PlayerWindow window, string bone) => window.Get(form =>
    {
        var model = Worked(form);
        return model.Now.Bones[model.BoneNames.Select(n => n.Text).ToList().IndexOf(bone)];
    });

    internal static string[] Chosen(PlayerWindow window) => window.Get(form =>
    {
        var model = Worked(form);
        return model.BoneNames.Where((_, i) => model.Now.Bones[i].IsSelected).Select(n => n.Text).ToArray();
    });

    /// <summary>The model that is worked on, or was before the camera.</summary>
    private static PmmModel Worked(MainForm form) => form.Editor.Edit!.Document.Models[form.Editor.Edit.Document.View.SelectedModel];

    internal static float Scale(PlayerWindow window) => window.Get(form => form.DeviceDpi / 96f);

    internal static void Click(PlayerWindow window, Point at, int keys = 0)
    {
        Hand(window, TimelineHand.LeftDown, at, LeftHeld | keys);
        Hand(window, TimelineHand.LeftUp, at, keys);
    }

    [Fact]
    public void Picture_ClickSelectsABone()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        Click(window, Seen(window, RigModel.Fixed));
        Assert.Equal([RigModel.Fixed], Chosen(window));
        Click(window, Seen(window, RigModel.SourceParent));
        Assert.Equal([RigModel.SourceParent], Chosen(window));

        // Shift adds one and takes it away again; where nothing is all stays.
        Click(window, Seen(window, RigModel.Fixed), TimelineHand.Shift);
        Assert.Equal([RigModel.Fixed, RigModel.SourceParent], Chosen(window));
        Click(window, Seen(window, RigModel.Fixed), TimelineHand.Shift);
        Click(window, new Point(3, 3));
        Assert.Equal([RigModel.SourceParent], Chosen(window));
        Assert.Equal("a.pmm - FacetStage", Title(window));
        Assert.False(window.HasFocus);
    }

    [Fact]
    public void Picture_BoxSelectsWhatIsInside()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        window.Run(Command.SelectBox);
        var at = Seen(window, RigModel.SourceParent);
        Drag(window, at - new Size(9, 9), new Size(18, 18));
        Assert.Contains(RigModel.SourceParent, Chosen(window));
        Assert.DoesNotContain(RigModel.Fixed, Chosen(window));
        var before = Chosen(window);

        // From the lower right to the upper left it is the same; given up it is nothing.
        Hand(window, TimelineHand.LeftDown, new Point(1, 1), LeftHeld);
        Hand(window, TimelineHand.MouseMove, new Point(2000, 2000), LeftHeld);
        window.Press(form => form.Picture, Keys.Escape);
        Hand(window, TimelineHand.LeftUp, new Point(2000, 2000));
        Assert.Equal(before, Chosen(window));
        Drag(window, at + new Size(9, 9), new Size(-18, -18));
        Assert.Equal(before, Chosen(window));
    }

    [Fact]
    public void Picture_DragMovesTheBoneWithTheMouse()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        window.Run(Command.MoveBones);
        var from = Seen(window, RigModel.SourceParent);
        Click(window, from);
        Drag(window, from, new Size(-40, 30));
        window.WaitForPictures(3);
        var to = Seen(window, RigModel.SourceParent);
        Assert.InRange(Math.Abs(to.X - from.X + 40) + Math.Abs(to.Y - from.Y - 30), 0, 2);
        var moved = Now(window, RigModel.SourceParent);
        Assert.True(moved is { IsEdited: true, Move: { X: < 0, Y: < 0 } });
        Assert.InRange(MathF.Abs(moved.Move.Z), 0, 1e-4f);
        Assert.Equal("*a.pmm - FacetStage", Title(window));

        // The whole way is one step.
        window.Run(Command.Undo);
        Assert.Equal((Vector3.Zero, "a.pmm - FacetStage"), (Now(window, RigModel.SourceParent).Move, Title(window)));

        // Esc in the middle: as if nothing had been.
        window.WaitForPictures(3);
        Hand(window, TimelineHand.LeftDown, from, LeftHeld);
        Hand(window, TimelineHand.MouseMove, from + new Size(20, 0), LeftHeld);
        Assert.NotEqual(Vector3.Zero, Now(window, RigModel.SourceParent).Move);
        window.Press(form => form.Picture, Keys.Escape);
        Hand(window, TimelineHand.MouseMove, from + new Size(60, 0), LeftHeld);
        Hand(window, TimelineHand.LeftUp, from + new Size(60, 0));
        Assert.Equal((Vector3.Zero, "a.pmm - FacetStage", false), (Now(window, RigModel.SourceParent).Move, Title(window), window.Get(form => form.Editor.Edit!.IsInGesture)));
    }

    [Fact]
    public void Picture_IconsMoveAndTurn()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        var scale = Scale(window);
        var up = new Size(5, -(int)(40 * scale));
        var pixels = -up.Height / scale;
        Click(window, Seen(window, RigModel.SourceParent));
        Drag(window, Icon(window, DragAxis.MoveX), up);
        BoneModels.Near(new Vector3(pixels * 0.05f, 0, 0), Now(window, RigModel.SourceParent).Move);
        Drag(window, Icon(window, DragAxis.MoveZ), up, keys: TimelineHand.Shift);
        BoneModels.Near(new Vector3(pixels * 0.05f, 0, -pixels * 0.5f), Now(window, RigModel.SourceParent).Move, 0.001f);
        Drag(window, Icon(window, DragAxis.TurnY), up, keys: TimelineHand.Ctrl);
        var expected = Quaternion.CreateFromAxisAngle(Vector3.UnitY, pixels * 0.001f);
        Assert.InRange((Now(window, RigModel.SourceParent).Turn - expected).Length(), 0, 1e-5f);

        // Only about its axis, whichever is pressed.
        window.WaitForPictures(3);
        Click(window, Seen(window, RigModel.Fixed));
        Assert.Equal([RigModel.Fixed], Chosen(window));
        Drag(window, Icon(window, DragAxis.TurnZ), up);
        var turn = Now(window, RigModel.Fixed).Turn;
        BoneModels.Near(RigModel.Axis, Vector3.Normalize(new Vector3(turn.X, turn.Y, turn.Z)));
        Assert.Equal(4, window.Get(form =>
        {
            var steps = 0;
            for (; form.Editor.Edit!.UndoName is not null; steps++)
            {
                form.Commands.Run(Command.Undo);
            }

            return steps;
        }));
    }

    /// <summary>Two bones, one hanging on the other: both turn, but the one below is moved only once.</summary>
    [Fact]
    public void Picture_SeveralBonesGoTogether()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        var root = window.Get(form => form.Session.Pose!.Models[0].Data.Bones[0].Name);
        window.Do(form => form.Editor.Select(document => KeySelection.Bones(document, 0,
            [.. document.Models[0].BoneNames.Index().Where(n => n.Item.Text == root || n.Item.Text == RigModel.SourceParent).Select(n => n.Index)], SelectMode.Only)));
        var up = new Size(0, -40);
        Drag(window, Icon(window, DragAxis.MoveY), up);
        Assert.NotEqual(0, Now(window, root).Move.Y);
        Assert.Equal(0, Now(window, RigModel.SourceParent).Move.Y);
        Drag(window, Icon(window, DragAxis.TurnY), up);
        Assert.NotEqual(0, Now(window, root).Turn.Y);
        Assert.NotEqual(0, Now(window, RigModel.SourceParent).Turn.Y);
    }

    [Fact]
    public void Mouse_LeavesTheWindow_EndsTheDrag()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        Click(window, Seen(window, RigModel.SourceParent));
        var icon = Icon(window, DragAxis.MoveY);
        var scale = Scale(window);

        // Far above the window it still goes on, and is let go there.
        Hand(window, TimelineHand.LeftDown, icon, LeftHeld);
        Hand(window, TimelineHand.MouseMove, new Point(icon.X, icon.Y - 1000), LeftHeld);
        Assert.Equal(1000 / scale * 0.05f, Now(window, RigModel.SourceParent).Move.Y, 0.001f);
        Hand(window, TimelineHand.LeftUp, new Point(icon.X, icon.Y - 1000));
        Assert.False(window.Get(form => form.Editor.Edit!.IsInGesture));
        Hand(window, TimelineHand.MouseMove, icon);
        Assert.Equal(1000 / scale * 0.05f, Now(window, RigModel.SourceParent).Move.Y, 0.001f);

        // Another window takes the mouse: what was done stays, as one step, and nothing goes on.
        Hand(window, TimelineHand.LeftDown, icon, LeftHeld);
        Hand(window, TimelineHand.MouseMove, icon + new Size(0, 100), LeftHeld);
        var before = Now(window, RigModel.SourceParent).Move.Y;
        window.Do(form => form.Picture.Capture = false);
        Assert.False(window.Get(form => form.Editor.Edit!.IsInGesture));
        Hand(window, TimelineHand.MouseMove, icon + new Size(0, 200), LeftHeld);
        Assert.Equal(before, Now(window, RigModel.SourceParent).Move.Y);
        window.Run(Command.Undo);
        Assert.Equal(1000 / scale * 0.05f, Now(window, RigModel.SourceParent).Move.Y, 0.001f);

        // Playing ends it too.
        Hand(window, TimelineHand.LeftDown, icon, LeftHeld);
        Hand(window, TimelineHand.MouseMove, icon + new Size(0, 100), LeftHeld);
        window.Press(form => form.Picture, Keys.P);
        Assert.Equal((true, false), (window.Playback.IsPlaying, window.Get(form => form.Editor.Edit!.IsInGesture)));
        var document = window.Get(form => form.Editor.Edit!.Document);
        Hand(window, TimelineHand.MouseMove, icon + new Size(0, 200), LeftHeld);
        Hand(window, TimelineHand.LeftUp, icon);
        Click(window, new Point(100, 100));
        Assert.Same(document, window.Get(form => form.Editor.Edit!.Document));
    }

    [Fact]
    public void EditingView_KeepsTheCameraKeys()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        var before = window.Get(form => form.Editor.Edit!.Document);
        var start = window.Session.Pose!.Camera;
        var scale = Scale(window);
        Drag(window, new Point(200, 100), new Size((int)(100 * scale), 0), RightDown, RightHeld);
        Drag(window, new Point(200, 100), new Size(0, (int)(40 * scale)), MiddleDown, MiddleHeld);
        window.Do(form => PlayerWindow.Send(Message.Create(form.Picture.Handle, Wheel, -120 << 16, 0)));
        window.WaitForPictures(3);
        var camera = window.Session.Pose!.Camera;
        Assert.Equal(start.Rotation.Y - ((int)(100 * scale) / scale * 0.01f), camera.Rotation.Y, 0.0001f);
        Assert.Equal(start.Target.Y + ((int)(40 * scale) / scale * 0.05f), camera.Target.Y, 0.0001f);
        Assert.Equal(start.Distance + 6, camera.Distance, 0.0001f);
        window.Run(Command.ViewTop);
        window.WaitForPictures(3);
        BoneModels.Near(new Vector3(MathF.PI / 2, 0, 0), window.Session.Pose!.Camera.Rotation);

        // Nothing of the project knows of it.
        Assert.Same(before, window.Get(form => form.Editor.Edit!.Document));
        Assert.Equal("a.pmm - FacetStage", Title(window));

        // Back to the camera of the project.
        window.Run(Command.ViewCamera);
        window.WaitForPictures(3);
        Assert.Equal((start.Target, start.Rotation, start.Distance), (window.Session.Pose!.Camera.Target, window.Session.Pose.Camera.Rotation, window.Session.Pose.Camera.Distance));

        // On the camera itself the same drags change what its panel shows, without a key, and each is a step.
        window.Run(Command.SwitchMode);
        Drag(window, new Point(200, 100), new Size((int)(100 * scale), 0), RightDown, RightHeld);
        var after = window.Get(form => form.Editor.Edit!.Document);
        Assert.Equal(before.CameraNow.Angle.Y - ((int)(100 * scale) / scale * 0.01f), after.CameraNow.Angle.Y, 0.0001f);
        Assert.True(before.Camera == after.Camera);
        window.Run(Command.Undo);
        Assert.Equal(before.CameraNow, window.Get(form => form.Editor.Edit!.Document.CameraNow));
    }

    [Fact]
    public void View_LooksAtTheBone()
    {
        using var window = Opened(Project());
        window.WaitForPictures(3);
        Click(window, Seen(window, RigModel.Fixed));
        window.Run(Command.LookAtBone);
        window.WaitForPictures(3);
        BoneModels.Near(new Vector3(-6, 12, 0), window.Session.Pose!.Camera.Target);
        window.Run(Command.LookAtModel);
        window.WaitForPictures(3);
        BoneModels.Near(Vector3.Zero, window.Session.Pose!.Camera.Target);
        window.Run(Command.LookAtModel);
        Assert.Equal((false, false), window.Get(form => (form.Panels.View.LooksAtModel, form.Panels.View.LooksAtBone)));
    }

    /// <summary>The buttons show what the mouse does, and it is saved as MMD writes it.</summary>
    [Fact]
    public void BonePanel_ChoosesWhatTheMouseDoes()
    {
        var file = Project();
        using var window = Opened(file);
        Assert.Equal([Command.SelectBones], Pressed());
        window.Do(form => form.Panels.Bone[Command.TurnBones].PerformClick());
        Assert.Equal([Command.TurnBones], Pressed());
        window.Run(Command.Save);
        Assert.Equal(3, Read(file).Settings.TimelineState[2]);
        window.Do(form => form.Panels.Bone[Command.MoveBones].PerformClick());
        window.Run(Command.Save);
        Assert.Equal(4, Read(file).Settings.TimelineState[2]);
        window.Open(file);
        Assert.Equal([Command.MoveBones], Pressed());
        window.Do(form => form.Panels.Bone[Command.SelectBox].PerformClick());
        window.Run(Command.Save);
        Assert.Equal(0, Read(file).Settings.TimelineState[2]);

        // While the film plays all of it is grey, and there is nothing over the picture.
        window.Press(form => form.Picture, Keys.P);
        Assert.False(window.Get(form => form.Panels.Bone[Command.TurnBones].Enabled));

        Command[] Pressed() => window.Get(form => new[] { Command.SelectBones, Command.SelectBox, Command.TurnBones, Command.MoveBones }.Where(c => form.Panels.Bone[c].IsPressed).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Handles_AreWhereTheyAreSeen(bool isLarge)
    {
        var scale = isLarge ? 1.5f : 1;
        var (size, bone) = (new Size((int)(800 * scale), (int)(450 * scale)), new Vector2(300, 200) * scale);
        Assert.Equal(PicturePart.None, Find(BoneMode.Turn, 0, 0));
        Assert.Equal(PicturePart.Ring, Find(BoneMode.Turn, 41, 0));
        Assert.Equal(PicturePart.RedBar, Find(BoneMode.Turn, 0, -25));
        Assert.Equal(PicturePart.BlueBar, Find(BoneMode.Turn, 25, 0));
        Assert.Equal(PicturePart.Circle, Find(BoneMode.Move, 0, 0));
        Assert.Equal(PicturePart.RedArrow, Find(BoneMode.Move, 45, 0));
        Assert.Equal(PicturePart.None, Find(BoneMode.Move, 25, 0));
        Assert.Equal(PicturePart.GreenArrow, Find(BoneMode.Move, 0, -45));
        Assert.Equal(PicturePart.None, Find(BoneMode.Select, 0, 0));
        foreach (var axis in Enum.GetValues<DragAxis>().Where(a => a != DragAxis.Free))
        {
            var icon = PictureHandles.IconOf(axis, size, scale);
            Assert.Equal(axis, PictureHandles.IconAt(new Vector2(icon.Left + (icon.Width / 2), icon.Top + (icon.Height / 2)), size, scale));
            Assert.True(new RectangleF(default, size).Contains(icon));
        }

        PicturePart Find(BoneMode mode, float x, float y) => PictureHandles.Find(bone + (new Vector2(x, y) * scale), bone, mode, scale);
    }
}
