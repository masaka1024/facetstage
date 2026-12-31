using System.Drawing;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <content>The timeline in the window: that the two belong together. What it does by itself stands in <see cref="TimelineTests"/>.</content>
public sealed partial class MainFormTests
{
    private static void Mouse(PlayerWindow window, int message, Func<TimelineView, Point> where, int keys = 0) => window.Do(form =>
    {
        var point = where(form.Side.Timeline.View);
        var text = (point.Y << 16) | (point.X & 0xFFFF);
        var m = Message.Create(form.Side.Timeline.View.Handle, message, keys, text);
        PlayerWindow.Send(m);
    });

    private static Point Cell(TimelineView view, int row, int frame) => view.Places.CellOf(row, frame) is var cell ? new(cell.Left + (cell.Width / 2), cell.Top + (cell.Height / 2)) : default;

    private static void Click(PlayerWindow window, Func<TimelineView, Point> where)
    {
        Mouse(window, TimelineHand.LeftDown, where);
        Mouse(window, TimelineHand.LeftUp, where);
    }

    private static int[] FirstBone(PlayerWindow window) => window.Get(form => form.Editor.Edit!.Document.Models[0].Bones[0].Select(k => k.Frame).ToArray());

    [Fact]
    public void Timeline_EditsTheProject()
    {
        var file = Project();
        using var window = Opened(file);
        window.Do(form => Assert.Equal(form.Editor.Edit!.Document.Models[0].BoneNames[0].Text, form.Side.Timeline.View.Rows[0].Name));
        window.Do(form => form.Side.Timeline.View.FirstFrame = 8995);
        Click(window, view => Cell(view, 0, 9000));
        Assert.Equal("a.pmm - FacetStage", Title(window));
        Assert.True(window.Get(form => form.Editor.Edit!.Document.Models[0].Bones[0][^1].IsSelected));

        // Esc gives the drag up, and nothing else.
        Mouse(window, TimelineHand.LeftDown, view => Cell(view, 0, 9000));
        Mouse(window, TimelineHand.MouseMove, view => Cell(view, 0, 8998));
        window.Press(form => form.Picture, Keys.Escape);
        Mouse(window, TimelineHand.LeftUp, view => Cell(view, 0, 8998));
        Assert.Equal([0, 9000], FirstBone(window));

        Mouse(window, TimelineHand.LeftDown, view => Cell(view, 0, 9000));
        Mouse(window, TimelineHand.MouseMove, view => Cell(view, 0, 8998));
        Mouse(window, TimelineHand.LeftUp, view => Cell(view, 0, 8998));
        Assert.Equal([0, 8998], FirstBone(window));
        Assert.Equal("*a.pmm - FacetStage", Title(window));
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        Assert.Equal([0, 9000], FirstBone(window));

        // The button for it, and the key.
        window.Do(form => form.Side.Timeline.Buttons.Delete.PerformClick());
        Assert.Equal([0], FirstBone(window));
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        window.Press(form => form.Picture, Keys.Delete);
        Assert.Equal([0], FirstBone(window));
        Assert.False(window.HasFocus);

        // Why keys cannot go somewhere stands where all such things stand.
        window.Do(form => form.Side.Timeline.View.Refuse("so nicht"));
        Assert.Equal("so nicht", window.Get(form => form.Notice.Message));
    }

    /// <summary>A click there means that a number that is half typed counts, and that the next keys mean the project.</summary>
    [Fact]
    public void Timeline_LeavesTheKeysToTheWindow()
    {
        using var window = Opened(Project());
        window.Type(form => form.Side.FrameBox, "7");
        Click(window, view => new Point(view.Places.NameWidth / 2, Cell(view, 0, 0).Y));
        Assert.True(window.Get(form => form.ActiveControl == form.Picture));
        Assert.Equal(7, window.Get(form => form.Editor.Edit!.Frame));
        window.Press(form => form.Picture, Keys.Right);
        Assert.Equal(8, window.Get(form => form.Editor.Edit!.Frame));
        window.WaitUntil(form => form.Side.Timeline.View.Frame == 8);

        // The name was that of a bone, so there is something to register now.
        Assert.True(window.Get(form => form.Commands.CanRun(Command.Register)));
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Equal([0, 8, 9000], FirstBone(window));
    }

    [Fact]
    public void Timeline_ScaleGoesToTheFrame()
    {
        using var window = Opened(Project());
        MoveBone(window);
        Mouse(window, TimelineHand.LeftDown, Above(3));
        Mouse(window, TimelineHand.MouseMove, Above(6));
        Assert.Equal((6, 0), (window.Playback.Frame, window.Get(form => form.Editor.Edit!.Frame)));
        window.WaitForPictures(5);
        window.Press(form => form.Picture, Keys.Escape);
        Assert.Equal((0, 0, 1), (window.Playback.Frame, window.Get(form => form.Editor.Edit!.Frame), window.Get(form => MovedTo(form.Editor.Edit!.Document))));

        Mouse(window, TimelineHand.LeftDown, Above(3));
        Mouse(window, TimelineHand.LeftUp, Above(3));
        Assert.Equal((3, 3, 0), (window.Playback.Frame, window.Get(form => form.Editor.Edit!.Frame), window.Get(form => MovedTo(form.Editor.Edit!.Document))));

        static Func<TimelineView, Point> Above(int frame) => view => new Point(Cell(view, 0, frame).X, 2);
    }

    /// <summary>While the film plays the frame stays in sight, and nothing can be edited.</summary>
    [Fact]
    public void Timeline_FollowsTheFilm()
    {
        using var window = Opened(Project());
        window.Press(form => form.Picture, Keys.P);
        window.WaitUntil(form => form.Side.Timeline.View is var view && view.FirstFrame > 0 && view.Frame >= view.FirstFrame && view.Frame < view.FirstFrame + view.Places.Frames);
        var before = window.Get(form => form.Editor.Edit!.Document);
        window.Do(form => form.Side.Timeline.View.FirstFrame = 0);
        Click(window, view => Cell(view, 0, 0));
        Click(window, view => new Point(view.Places.NameWidth / 2, Cell(view, 0, 0).Y));
        Assert.True(window.Playback.IsPlaying);
        Assert.Same(before, window.Get(form => form.Editor.Edit!.Document));
        window.Press(form => form.Picture, Keys.P);
        window.WaitUntil(form => form.Side.Timeline.View.Frame == (int)form.Session.Playback!.Frame);
    }

    /// <summary>In camera mode Enter registers what the clicked row stands for, and nothing before one is clicked.</summary>
    [Fact]
    public void Timeline_RegistersTheChosenRow()
    {
        using var window = Opened(Project());
        window.Run(Command.SwitchMode);
        Assert.False(window.Get(form => form.Commands.CanRun(Command.Register)));
        window.Press(form => form.Picture, Keys.Right);
        Click(window, view => new Point(view.Places.NameWidth / 2, Cell(view, 1, 0).Y));
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Equal((1, 2), window.Get(form => (form.Editor.Edit!.Document.Camera.Length, form.Editor.Edit.Document.Light.Length)));
        Assert.Contains("照明", window.Get(form => form.Editor.Edit!.UndoName));

        // Back at the model it is for the bones again.
        window.Run(Command.SwitchMode);
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Equal((2, Texts.RegisteringBones.ToString()), window.Get(form => (form.Editor.Edit!.Document.Light.Length, form.Editor.Edit.UndoName)));
    }

    private string ProjectWithWidth(int width)
    {
        var file = Project();
        var document = Read(file);
        using var stream = File.Create(file);
        Formats.PmmWriter.Write(stream, document with { View = document.View with { TimelineWidth = width } });
        return file;
    }

    private static void Drag(PlayerWindow window, int message, int x) => window.Do(form =>
        PlayerWindow.Send(Message.Create(form.Grip.Handle, message, 1, (5 << 16) | (x & 0xFFFF))));

    /// <summary>The numbers of MMD are pixels of a screen without scaling. Whatever the file says, both the picture and the timeline are there.</summary>
    [Theory]
    [InlineData(595, 595)]
    [InlineData(250, SideColumn.Wide)]
    [InlineData(0, SideColumn.Wide)]
    [InlineData(-7, SideColumn.Wide)]
    [InlineData(int.MinValue, SideColumn.Wide)]
    [InlineData(100_000, 1290 - MainForm.SmallestPicture)]
    [InlineData(int.MaxValue, 1290 - MainForm.SmallestPicture)]
    public void Timeline_WidthComesFromTheProject(int inFile, int shown)
    {
        var file = ProjectWithWidth(inFile);
        using var window = Opened(file);
        foreach (var dpi in new[] { 96, 120, 144, 192 })
        {
            window.Do(form => form.Rescale(dpi));
            window.ResizeBeyondTheScreen(1290 * dpi / 96, 900 * dpi / 96, form =>
            {
                Assert.InRange(form.Side.Width - (shown * dpi / 96), -1, 1);
                Assert.True(form.Side.Right <= form.Grip.Left && form.Grip.Right <= form.Picture.Parent!.Left && form.Grip.Width >= 4 * dpi / 96);
                Assert.True(form.Picture.Parent.Width >= (MainForm.SmallestPicture - 8) * dpi / 96, $"{form.Picture.Parent.Bounds}");
                Assert.False(form.Side.HorizontalScroll.Visible || form.Side.VerticalScroll.Visible);
                Check(form.Side);
            });
        }

        // In a narrow window it is narrow as well, and that does not change what the project says.
        window.Do(form => form.Rescale(96));
        window.Resize(480, 640, form => Assert.True(form.Side.Width == Math.Min(shown, 480 - MainForm.SmallestPicture) && form.Picture.Parent!.Width > 180, $"{form.Side.Bounds} {form.Picture.Parent!.Bounds}"));
        window.Resize(1290, 900, form => Assert.InRange(form.Side.Width - shown, -1, 1));
        window.Run(Command.Save);
        Assert.Equal(inFile, Read(file).View.TimelineWidth);
    }

    /// <summary>
    /// The scaling of Windows can change while the window is minimised. It comes back as large as it was, and not as small as it can be at all, where there is hardly any room for the picture
    /// and the timeline is narrow. Also a project that was opened meanwhile has its width.
    /// </summary>
    [Theory]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void Minimised_OtherScaling_ComesBackAsItWas(int dpi)
    {
        using var window = Opened(Project());
        window.Do(form => form.Rescale(96));
        window.Resize(1290, 900);
        window.Minimize();
        window.Open(ProjectWithWidth(400), isSeen: false);
        window.Do(form => form.Rescale(dpi));
        window.Restore();
        window.WaitForPictures(3);
        Assert.Equal((new Size(1290, 900), 400 * dpi / 96), window.Get(form => (form.ClientSize, form.Side.Width)));

        // It still cannot be made smaller than there is room for.
        window.Resize(form => form.Size = new Size(100, 100), form => Assert.Equal((480 * dpi / 96, 400 * dpi / 96), (form.Width, form.Height)));
    }

    /// <summary>Like a folded panel it is saved with the project, but there is nothing to ask about and nothing to undo.</summary>
    [Theory]
    [InlineData(96)]
    [InlineData(192)]
    public void Timeline_WidthIsDragged(int dpi)
    {
        var file = Project();
        using (var window = Opened(file))
        {
            window.Do(form => form.Rescale(dpi));
            window.ResizeBeyondTheScreen(1290 * dpi / 96, 900 * dpi / 96);
            var frames = window.Get(form => form.Side.Timeline.View.Places.Frames);
            Drag(window, TimelineHand.LeftDown, 2);
            Drag(window, TimelineHand.MouseMove, 2 + (100 * dpi / 96));

            // It goes along with the mouse, which so stands at the same place of the edge again.
            Drag(window, TimelineHand.MouseMove, 2 + (36 * dpi / 96));
            Assert.Equal(400 * dpi / 96, window.Get(form => form.Side.Width));
            Assert.True(window.Get(form => form.Side.Timeline.View.Places.Frames) >= frames + 10);
            Drag(window, TimelineHand.LeftUp, 2);
            Drag(window, TimelineHand.MouseMove, 80);
            Assert.Equal((400 * dpi / 96, "a.pmm - FacetStage", null), window.Get(form => (form.Side.Width, form.Text, form.Editor.Edit!.UndoName)));

            // Given up, it is as before.
            foreach (var isEscape in new[] { true, false })
            {
                Drag(window, TimelineHand.LeftDown, 2);
                Drag(window, TimelineHand.MouseMove, 90);
                Assert.True(window.Get(form => form.Grip.IsDragging));
                if (isEscape)
                {
                    window.Press(form => form.Picture, Keys.Escape);
                }
                else
                {
                    window.Do(form => PlayerWindow.Send(Message.Create(form.Grip.Handle, TimelineHand.CaptureChanged, 0, 0)));
                }

                Drag(window, TimelineHand.MouseMove, 50);
                Assert.Equal((400 * dpi / 96, false), window.Get(form => (form.Side.Width, form.Grip.IsDragging)));
            }

            // Also while the film plays.
            window.Press(form => form.Picture, Keys.P);
            Drag(window, TimelineHand.LeftDown, 2);
            Drag(window, TimelineHand.MouseMove, 2 + (20 * dpi / 96));
            Drag(window, TimelineHand.LeftUp, 2);
            window.Press(form => form.Picture, Keys.P);
            Assert.False(window.HasFocus);
            window.Run(Command.Save);
            Assert.Equal(420, Read(file).View.TimelineWidth);

            // Not further than the picture needs room, nor so far that the buttons do not fit.
            Drag(window, TimelineHand.LeftDown, 2);
            Drag(window, TimelineHand.MouseMove, 9000);
            Assert.Equal((1290 - MainForm.SmallestPicture) * dpi / 96, window.Get(form => form.Side.Width));
            Drag(window, TimelineHand.MouseMove, -9000);
            Assert.Equal(SideColumn.Wide * dpi / 96, window.Get(form => form.Side.Width));
            Drag(window, TimelineHand.LeftUp, 0);
            Assert.Empty(window.Dialogs.Said);
        }

        using var next = Opened(file);
        Assert.Equal(420, next.Get(form => form.Side.Width));
        next.Do(form => form.IsPlaybackOnly = true);
        Assert.False(next.Get(form => form.Grip.Visible));
    }

    /// <summary>Where the user has scrolled and which groups are open is saved as MMD does it, and is no change.</summary>
    [Fact]
    public void Timeline_StateIsSaved()
    {
        var file = Project();
        bool[] open;
        using (var window = Opened(file))
        {
            var group = window.Get(form => form.Side.Timeline.View.Rows.Index().First(r => r.Item.IsGroup).Index);
            Click(window, view => new Point(2, Cell(view, group, 0).Y));
            window.Do(form => form.Side.Timeline.View.FirstFrame = 50);
            Assert.Equal("a.pmm - FacetStage", Title(window));
            window.Run(Command.Save);
            open = window.Get(form => form.Editor.Edit!.Document.Models[0].Panel.OpenFrames.ToArray());
            Assert.Single(open, o => o);
        }

        Assert.Equal((50, true), (Read(file).Settings.TimelineState[0], open.SequenceEqual(Read(file).Models[0].Panel.OpenFrames)));
        using var next = Opened(file);
        Assert.Equal((50, true), next.Get(form => (form.Side.Timeline.View.FirstFrame, form.Side.Timeline.View.Rows.Any(r => r.IsOpen))));
        next.Do(form => form.Side.Timeline.Buttons.ShowCurrent.PerformClick());
        Assert.Equal(0, next.Get(form => form.Side.Timeline.View.FirstFrame));
    }
}
