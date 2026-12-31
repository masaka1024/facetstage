using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.MainFormTests;
using static FacetStage.Tests.PanelTests;
using Image = FacetStage.Formats.Image;

namespace FacetStage.Tests;

/// <summary>What is behind the scene, by the commands of the window, by files that are dropped and with the marks above the picture. The films here need no codec.</summary>
[Collection(GpuCollection.Name)]
public sealed class BackdropWindowTests : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public BackdropWindowTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        Directory.CreateDirectory(In(@"MMD\UserFile\BackGround"));
    }

    public void Dispose() => _folder.Dispose();

    private string In(string name) => Path.Combine(_folder.Path, name);

    /// <summary>In camera mode.</summary>
    private PlayerWindow Opened(string? project = null)
    {
        var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        window.Open(project ?? ProjectPlayTests.Write(_folder, "a", hasSound: false));
        window.Do(form => form.Editor.WorkOn(null));
        return window;
    }

    /// <summary>One colour, which is that of the only picture.</summary>
    private string Film(string name, byte grey, int width = 64, int? height = null)
    {
        var video = AviVideo.Uncompressed(width, height ?? width, 24, 30, 1);
        using var writer = new AviWriter(File.Create(In(name)), video, null, 1);
        writer.Add([.. Enumerable.Repeat(grey, AviFormat.PictureSize(video))], true);
        writer.Finish();
        return In(name);
    }

    private string Picture(string name, byte grey, int width = 64, int height = 64)
    {
        PngWriter.Save(In(name), new Image(width, height, [.. Enumerable.Range(0, width * height).SelectMany(_ => (byte[])[grey, grey, grey, 255])]));
        return In(name);
    }

    private static void Ready(PlayerWindow window)
    {
        window.WaitUntil(form => form.Editor.CanEdit && !form.Notice.Message.Contains("読み込んでいます"));
        window.WaitForPictures(2);
    }

    private static void Load(PlayerWindow window, string file, Command command)
    {
        window.Dialogs.File = file;
        Assert.True(CanRun(window, command), $"{command} is grey.");
        window.Run(command);
        Ready(window);
    }

    private static bool CanRun(PlayerWindow window, Command command) => window.Get(form => form.Commands.CanRun(command));

    private static bool IsOn(PlayerWindow window, Command command) => window.Get(form => form.Menu.IsOn(command, form.Editor.Edit?.Document));

    private static string Notice(PlayerWindow window) => window.Get(form => form.Notice.Message);

    private static string? UndoName(PlayerWindow window) => window.Get(form => form.Editor.Edit!.UndoName);

    private static PmmBackground Of(PlayerWindow window, bool isFilm) => BackdropEdits.Of(Document(window), isFilm);

    /// <summary>The upper left corner of the picture, where no model is.</summary>
    private static byte Seen(PlayerWindow window) => window.Picture().Rgba[0];

    private static void Hand(PlayerWindow window, Func<HeadStrip, DragMark> mark, int message, int x, int y, int keys = 0) => window.Do(form =>
        PlayerWindow.Send(Message.Create(mark(form.Head).Handle, message, keys, (y << 16) | (x & 0xFFFF))));

    /// <summary>The way is one in pixels without scaling, gone in two steps. The key is let go after the first.</summary>
    private static void Drag(PlayerWindow window, Func<HeadStrip, DragMark> mark, int right, int down, int key, bool letsGo = true)
    {
        var scale = Scale(window);
        Hand(window, mark, TimelineHand.LeftDown, 5, 5, LeftHeld | key);
        Hand(window, mark, TimelineHand.MouseMove, 5 + (int)(right / 2 * scale), 5 + (int)(down / 2 * scale), LeftHeld | key);
        Hand(window, mark, TimelineHand.MouseMove, 5 + (int)(right * scale), 5 + (int)(down * scale), LeftHeld);
        if (letsGo)
        {
            Hand(window, mark, TimelineHand.LeftUp, 5, 5);
        }
    }

    [Fact]
    public void Load_ShowsAtOnce_AndLetsGo()
    {
        using var window = Opened();
        Assert.Equal((255, false, false), (Seen(window), CanRun(window, Command.ShowFilm), CanRun(window, Command.ShowPicture)));
        Load(window, Film("a.avi", 40), Command.LoadFilm);
        Assert.Equal(("", "背景AVIの読込"), (Notice(window), UndoName(window)));
        Assert.Equal(In(@"MMD\UserFile\BackGround"), window.Dialogs.FileQuestions[^1].Folder);

        // 64x64 over the width of an output of 16:9 or so.
        var (width, height) = window.Get(form => (form.Editor.Edit!.Document.View.Width, form.Editor.Edit.Document.View.Height));
        Assert.Equal(new PmmBackground(In("a.avi"), 0, (int)((1280.0 * height / width - 1280) / 2), 20, true), Of(window, true));
        Assert.Equal((40, true), (Seen(window), IsOn(window, Command.ShowFilm)));

        // Another one: the old one is free. With undo and redo each is there again.
        Load(window, Film("b.avi", 80), Command.LoadFilm);
        Assert.Equal(80, Seen(window));
        File.Move(In("a.avi"), In("c.avi"));
        File.Move(In("c.avi"), In("a.avi"));
        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal((40, In("a.avi")), (Seen(window), Of(window, true).File.Text));
        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal((255, ""), (Seen(window), Of(window, true).File.Text));
        File.Delete(In("a.avi"));
        window.Run(Command.Redo);
        window.WaitUntil(form => form.Editor.CanEdit);
        window.Run(Command.Redo);
        Ready(window);
        Assert.Equal(80, Seen(window));

        // Hidden, nothing holds it either.
        window.Run(Command.ShowFilm);
        window.WaitForPictures(2);
        Assert.Equal((255, false, "背景AVI表示の切り替え"), (Seen(window), IsOn(window, Command.ShowFilm), UndoName(window)));
        Film("b.avi", 120);
        window.Run(Command.ShowFilm);
        window.WaitForPictures(2);
        Assert.Equal((120, true), (Seen(window), IsOn(window, Command.ShowFilm)));

        // The picture is behind the film, and showing one of them says nothing about the other.
        Load(window, Picture("p.png", 200), Command.LoadPicture);
        Assert.Equal((120, "背景画像の読込", true, true), (Seen(window), UndoName(window), IsOn(window, Command.ShowFilm), IsOn(window, Command.ShowPicture)));
        window.Run(Command.ShowFilm);
        window.WaitForPictures(2);
        Assert.Equal((200, 20f), (Seen(window), Of(window, false).Size));
        window.Run(Command.ShowPicture);
        window.WaitForPictures(2);
        Assert.Equal(255, Seen(window));
        _gpu.CheckDebugLayer();
    }

    /// <summary>Another program has written it anew. That it was moved is over then.</summary>
    [Fact]
    public void Load_TheSameAgain_ReadsItAgain()
    {
        using var window = Opened();
        foreach (var (command, isFilm, make) in new (Command, bool, Func<string, byte, int, string>)[]
            { (Command.LoadFilm, true, (name, grey, side) => Film(name + ".avi", grey, side)), (Command.LoadPicture, false, (name, grey, side) => Picture(name + ".png", grey, side, side)) })
        {
            Load(window, make("a", 40, 64), command);
            window.Run(isFilm ? Command.ShowFilm : Command.ShowPicture);
            window.WaitForPictures(2);
            make("a", 90, 32);
            Load(window, Of(window, isFilm).File.Text, command);
            window.WaitForPictures(2);
            Assert.Equal((90, 40f, true), (Seen(window), Of(window, isFilm).Size, Of(window, isFilm).IsShown));

            if (isFilm)
            {
                // Out of the way of the picture.
                window.Run(Command.ShowFilm);
            }
        }

        // With the same numbers it is no step.
        var before = Document(window);
        Picture("a.png", 150, 32, 32);
        Load(window, In("a.png"), Command.LoadPicture);
        window.WaitForPictures(2);
        Assert.Same(before, Document(window));
        Assert.Equal(150, Seen(window));

        // ﾃｸｽﾁｬ読直し has it, too.
        Picture("a.png", 170, 32, 32);
        window.Run(Command.ReloadTextures);
        window.WaitForPictures(2);
        Assert.Equal(170, Seen(window));

        Assert.Equal("", Notice(window));
        _gpu.CheckDebugLayer();
    }

    /// <summary>The picture was drawn anew while the project did not have it. The window must not show the one that it still knows; what is written never did.</summary>
    [Fact]
    public void Load_DrawnAnewAfterUndo_IsSeenAsItIsWritten()
    {
        using var window = Opened();
        TakeSizeOfTheWindow(window);
        Load(window, Picture("p.png", 40), Command.LoadPicture);
        Assert.Equal(40, Seen(window));
        window.Run(Command.Undo);
        Ready(window);
        Picture("p.png", 90, 32, 64);
        Load(window, In("p.png"), Command.LoadPicture);
        AssertSeenAsWritten(window, 90, new BackdropSize(32, 64));
    }

    /// <summary>Undo and redo bring the file as it is by then, not what was read of it before.</summary>
    [Fact]
    public void Undo_ToAPictureDrawnAnew_IsSeenAsItIsWritten()
    {
        using var window = Opened();
        TakeSizeOfTheWindow(window);
        Load(window, Picture("p.png", 40), Command.LoadPicture);
        window.Run(Command.Undo);
        Ready(window);

        // The place and the size are those of before, so it has to be as wide to cover all.
        Picture("p.png", 90, 64, 128);
        window.Run(Command.Redo);
        Ready(window);
        AssertSeenAsWritten(window, 90, new BackdropSize(64, 128));

        Load(window, Picture("q.png", 60), Command.LoadPicture);
        Assert.Equal(60, Seen(window));
        Picture("p.png", 120, 64, 96);
        window.Run(Command.Undo);
        Ready(window);
        AssertSeenAsWritten(window, 120, new BackdropSize(64, 96));
    }

    /// <summary>The user has moved the file to another place and loads it from there. Nobody needs the old place any more, so nothing is to be said of it, also when some more pictures come before the new project does.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_AfterTheOldOneHasGone_WarnsOfNothing(bool isFilm)
    {
        using var window = Opened();
        var command = isFilm ? Command.LoadFilm : Command.LoadPicture;
        string Name(int i) => i + (isFilm ? ".avi" : ".png");
        Load(window, isFilm ? Film(Name(0), 40) : Picture(Name(0), 40), command);
        File.Move(In(Name(0)), In(Name(1)));

        // Whoever looks for the files of a project waits for this.
        var locator = window.Session.Project!.Locator;
        window.Dialogs.File = In(Name(1));
        lock (locator)
        {
            window.Run(command);
            window.WaitUntil(form => BackdropEdits.Of(form.Editor.Edit!.Document, isFilm).File.Text == In(Name(1)));
            window.WaitForPictures(3);
            Assert.Equal(In(Name(0)), isFilm ? window.Session.Project!.Film : window.Session.Project!.Picture);
            Assert.Equal(40, Seen(window));
        }

        Ready(window);
        Assert.Equal(In(Name(1)), isFilm ? window.Session.Project!.Film : window.Session.Project!.Picture);
        Assert.Equal((40, "", "警告なし"), (Seen(window), window.Get(form => form.WarningList.Text), window.Get(form => form.Bar.Warnings.Text)));
        Assert.Equal("", Notice(window));
        _gpu.CheckDebugLayer();
    }

    /// <summary>The project names the file otherwise than the user does now.</summary>
    [Fact]
    public void Load_TheSameByAnotherName_IsSeenAsItIsWritten()
    {
        var file = ProjectPlayTests.Write(_folder, "a", hasSound: false);
        var document = Formats.PmmReader.Read(new MemoryStream(File.ReadAllBytes(file)), ModelLoader.Load);
        using (var stream = File.Create(file))
        {
            PmmWriter.Write(stream, document with { Settings = document.Settings with { Picture = new PmmBackground("p.png", 0, 0, 20, true) } });
        }

        Picture("p.png", 40);
        using var window = Opened(file);
        TakeSizeOfTheWindow(window);
        Assert.Equal((40, "p.png"), (Seen(window), Of(window, false).File.Text));
        Picture("p.png", 90, 32, 64);
        Load(window, In("p.png"), Command.LoadPicture);
        Assert.Equal(In("p.png"), Of(window, false).File.Text);
        AssertSeenAsWritten(window, 90, new BackdropSize(32, 64));
    }

    /// <summary>So that a picture that is written is as large as the one in the window. The axes are in both.</summary>
    private static void TakeSizeOfTheWindow(PlayerWindow window)
    {
        window.WaitForPictures(2);
        window.Do(form => form.Editor.Do("大きさ", (PmmDocument document) => document with { View = document.View with { Width = form.Session.Pose!.Width, Height = form.Session.Pose.Height } }));
        window.WaitForPictures(2);
    }

    private void AssertSeenAsWritten(PlayerWindow window, byte grey, BackdropSize size)
    {
        window.WaitForPictures(2);
        var seen = window.Picture();
        (window.Dialogs.SaveFile, window.Dialogs.SaveKind) = (In("out.png"), 0);
        window.Run(Command.ExportPicture);
        window.WaitUntil(form => !form.Editor.IsExporting);
        var written = WicDecoder.Load(In("out.png"));
        Assert.Equal((grey, (seen.Width, seen.Height)), (written.Rgba[0], (written.Width, written.Height)));
        Assert.Equal(grey, seen.Rgba[0]);
        Assert.Equal(size, window.Get(form => form.Session.BackdropSizeOf(false)));
        Assert.True(written.Rgba.AsSpan().SequenceEqual(seen.Rgba), "The window shows another picture than the one that is written.");
        Assert.Equal("", Notice(window));
        _gpu.CheckDebugLayer();
    }

    /// <summary>Made anew, and too large now: the project keeps what it has, and so does the window.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_TheSameTooLargeNow_ChangesNothing(bool isFilm)
    {
        using var window = Opened();
        var (name, command) = isFilm ? ("a.avi", Command.LoadFilm) : ("a.png", Command.LoadPicture);
        Load(window, isFilm ? Film(name, 40) : Picture(name, 40), command);
        var before = Document(window);

        // Nobody holds the name.
        File.Move(In(name), In("old"));
        _ = isFilm ? Film(name, 90, Project.LargestSize + 1, 1) : Picture(name, 90, Project.LargestSize + 1, 1);
        Load(window, In(name), command);
        window.WaitForPictures(2);
        Assert.Contains(name, Notice(window));
        Assert.Contains($"{Project.LargestSize + 1}", Notice(window));
        Assert.Same(before, Document(window));
        Assert.Equal((40, new BackdropSize(64, 64)), (Seen(window), window.Get(form => form.Session.BackdropSizeOf(isFilm))));
    }

    [Fact]
    public void Load_Unreadable_KeepsTheProject()
    {
        using var window = Opened();
        Load(window, Film("good.avi", 40), Command.LoadFilm);
        var before = Document(window);
        var cut = File.ReadAllBytes(In("good.avi"));
        foreach (var (command, file) in new[]
        {
            (Command.LoadFilm, _folder.Write("壊.avi", [1, 2, 3])), (Command.LoadFilm, _folder.Write("短.avi", cut[..(cut.Length / 2)])), (Command.LoadFilm, In("無.avi")), (Command.LoadPicture, _folder.Write("壊.png", [1, 2, 3])),
            (Command.LoadPicture, In("無.jpg")), (Command.LoadPicture, Picture("大.png", 1, Project.LargestSize + 1, 1)),
        })
        {
            Load(window, file, command);
            Assert.Contains(Path.GetFileName(file), Notice(window));
            Assert.Same(before, Document(window));
            Assert.Equal(40, Seen(window));
        }
    }

    /// <summary>It is said before anything looks for the file.</summary>
    [Fact]
    public void Path_NotInCp932_IsRefused()
    {
        using var window = Opened();
        var before = Document(window);
        Directory.CreateDirectory(In("한국어"));
        Load(window, Film(@"한국어\a.avi", 40), Command.LoadFilm);
        Assert.Contains("a.avi", Notice(window));
        Assert.Same(before, Document(window));
        window.Drop(Picture(@"한국어\b.png", 40));
        window.WaitUntil(form => form.Notice.Message.Contains("b.png"));
        Assert.Same(before, Document(window));
    }

    [Fact]
    public void Drop_FilmAndPicture()
    {
        using var window = Opened();
        window.Drop(Picture("p.PNG", 200), Film("f.avi", 40));
        window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Document.Settings is { Film.IsShown: true, Picture.IsShown: true });
        Ready(window);
        Assert.Equal(("", 40), (Notice(window), Seen(window)));
        Assert.Equal((In("f.avi"), In("p.PNG")), (Of(window, true).File.Text, Of(window, false).File.Text));

        // A step each.
        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal((true, false), (IsOn(window, Command.ShowFilm), IsOn(window, Command.ShowPicture)));
        foreach (var name in new[] { "q.bmp", "r.jpg" })
        {
            // Whatever its name says, it is looked at.
            window.Drop(Picture(name, 90));
            window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Document.Settings.Picture.File.Text == In(name));
        }

        window.Drop(_folder.Write("歌.mp3", [1]));
        window.WaitUntil(form => form.Notice.Message.Contains("歌.mp3"));
        Assert.All(["AVI", "BMP", "JPG", "PNG"], kind => Assert.Contains(kind, Notice(window)));
    }

    /// <summary>With Shift the film, with Ctrl the picture, as it was when the button was pressed.</summary>
    [Fact]
    public void Drag_IsOneUndo()
    {
        using var window = Opened();
        Load(window, Film("f.avi", 40), Command.LoadFilm);
        Load(window, Picture("p.png", 200), Command.LoadPicture);
        var view = window.Get(form => (int)(form.Session.Pose!.Width / Scale(window)));
        foreach (var (isFilm, key) in new[] { (true, TimelineHand.Shift), (false, TimelineHand.Ctrl), (true, TimelineHand.Shift | TimelineHand.Ctrl) })
        {
            foreach (var isLens in new[] { false, true })
            {
                var (document, before, other) = (Document(window), Of(window, isFilm), Of(window, !isFilm));
                Drag(window, head => isLens ? head.ZoomMark : head.SlideMark, 8, -16, key);
                var expected = new BackdropDrag(before, isFilm, (64, 64), view);
                foreach (var _ in Enumerable.Range(0, 2))
                {
                    if (isLens)
                    {
                        expected.Resize(-8);
                    }
                    else
                    {
                        expected.Move(4, -8);
                    }
                }

                Assert.Equal((BackdropEdits.Of(expected.Change(document), isFilm), other), (Of(window, isFilm), Of(window, !isFilm)));
                Assert.NotEqual(before, Of(window, isFilm));
                Assert.Equal(isFilm ? isLens ? "背景AVIの大きさの変更" : "背景AVIの移動" : isLens ? "背景画像の大きさの変更" : "背景画像の移動", UndoName(window));
                window.Run(Command.Undo);
                Assert.Equal((before, "背景画像の読込"), (Of(window, isFilm), UndoName(window)));
            }
        }

        Assert.Equal("", Notice(window));
        _gpu.CheckDebugLayer();
    }

    /// <summary>With size 0 nothing is to be seen, but it is there: it grows from where its upper left corner is.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Backdrop_SizeZero_CanBeHeldAfterReopening(bool isFilm)
    {
        using var window = Opened();
        Load(window, isFilm ? Film("f.avi", 40) : Picture("p.png", 40), isFilm ? Command.LoadFilm : Command.LoadPicture);
        window.Do(form => form.Editor.Do("0", (PmmDocument document) => BackdropEdits.Place(document, isFilm, 30, 20, 0)));
        window.Dialogs.SaveAs = In("b.pmm");
        window.Run(Command.SaveAs);
        window.Do(form => form.Create());
        window.WaitUntil(form => form.Editor.Project is { File: null } && form.Editor.CanEdit);
        window.Open(In("b.pmm"));
        Ready(window);
        window.Do(form => form.Editor.WorkOn(null));
        var (before, key) = (Of(window, isFilm), isFilm ? TimelineHand.Shift : TimelineHand.Ctrl);
        Assert.Equal((30, 20, 0f, true, 255), (before.X, before.Y, before.Size, before.IsShown, Seen(window)));

        Drag(window, head => head.SlideMark, 8, 8, key);
        var moved = Of(window, isFilm);
        Assert.True(moved.X > 30 && moved.Y > 20 && moved.Size == 0, moved.ToString());
        window.Run(Command.Undo);
        Assert.Equal(before, Of(window, isFilm));
        Drag(window, head => head.ZoomMark, 0, -200, key);
        Assert.True(Of(window, isFilm).Size > 0);
        Ready(window);
        window.WaitUntil(form => window.Picture().Rgba.Chunk(4).Any(p => Math.Abs(p[0] - 40) < 4));
        Assert.Equal("", Notice(window));
        _gpu.CheckDebugLayer();
    }

    /// <summary>The key that says which of the two is meant is still held when Esc is pressed. The buttons for files are grey only as long as something is dragged.</summary>
    [Theory]
    [InlineData(true, false, Keys.Shift)]
    [InlineData(true, true, Keys.Shift)]
    [InlineData(false, false, Keys.Control)]
    [InlineData(false, true, Keys.Control | Keys.Shift)]
    [InlineData(true, false, Keys.Alt | Keys.Shift)]
    public void Drag_IsGivenUp_WithTheKeyHeld(bool isFilm, bool isLens, Keys held)
    {
        using var window = Opened();
        Load(window, isFilm ? Film("f.avi", 40) : Picture("p.png", 40), isFilm ? Command.LoadFilm : Command.LoadPicture);
        var (before, step) = (Document(window), UndoName(window));
        foreach (var isKept in new[] { false, true })
        {
            Drag(window, head => isLens ? head.ZoomMark : head.SlideMark, 8, -16, isFilm ? TimelineHand.Shift : TimelineHand.Ctrl, letsGo: false);
            Assert.NotEqual(BackdropEdits.Of(before, isFilm), Of(window, isFilm));
            Assert.False(CanRun(window, Command.LoadModel));
            if (!isKept)
            {
                window.Press(form => form, Keys.Escape | held);
                Assert.Same(before, Document(window));
                Assert.Equal(step, UndoName(window));
                Assert.Empty(window.WrongButtons);
            }

            Hand(window, head => isLens ? head.ZoomMark : head.SlideMark, TimelineHand.LeftUp, 5, 5);
            Assert.Equal(isKept, Document(window) != before);
            Assert.True(CanRun(window, Command.LoadModel) && CanRun(window, Command.ExportFilm));
            Assert.Empty(window.WrongButtons);
        }
    }

    /// <summary>Esc, another window in front, the way back, and a size of 0, at which nothing is seen of it.</summary>
    [Fact]
    public void Drag_EndsInAllWays()
    {
        using var window = Opened();
        Load(window, Film("f.avi", 40), Command.LoadFilm);
        var before = Document(window);
        Drag(window, head => head.SlideMark, 8, 8, TimelineHand.Shift, letsGo: false);
        Assert.NotEqual(before.Settings.Film, Of(window, true));
        window.Press(form => form, Keys.Escape);
        Assert.Equal((before.Settings.Film, "背景AVIの読込"), (Of(window, true), UndoName(window)));
        Hand(window, head => head.SlideMark, TimelineHand.MouseMove, 90, 90, LeftHeld);
        Assert.Equal(before.Settings.Film, Of(window, true));
        Hand(window, head => head.SlideMark, TimelineHand.LeftUp, 90, 90);

        Drag(window, head => head.SlideMark, 8, 8, TimelineHand.Shift, letsGo: false);
        window.Do(form => form.Head.SlideMark.Capture = false);
        Assert.Equal("背景AVIの移動", UndoName(window));
        Hand(window, head => head.SlideMark, TimelineHand.MouseMove, 90, 90, LeftHeld);
        Assert.Equal(before.Settings.Film.X + 40, Of(window, true).X);
        window.Run(Command.Undo);

        Drag(window, head => head.SlideMark, 8, 8, TimelineHand.Shift, letsGo: false);
        Hand(window, head => head.SlideMark, TimelineHand.MouseMove, 5, 5, LeftHeld);
        Hand(window, head => head.SlideMark, TimelineHand.LeftUp, 5, 5);
        Assert.Equal("背景AVIの読込", UndoName(window));

        window.Do(form => form.Editor.Do("大きさ0", document => BackdropEdits.Place(document, true, 0, 0, 0)));
        window.WaitForPictures(2);
        Drag(window, head => head.ZoomMark, 0, -20, TimelineHand.Shift);
        Assert.Equal(0.2f, Of(window, true).Size, 0.0001f);
    }

    /// <summary>Neither what is not there nor what is hidden, and nothing while the film plays.</summary>
    [Fact]
    public void Drag_OfNothing_DoesNothing()
    {
        using var window = Opened();
        void Nothing()
        {
            var before = Document(window);
            foreach (var key in new[] { TimelineHand.Shift, TimelineHand.Ctrl })
            {
                Drag(window, head => head.SlideMark, 8, 8, key);
                Drag(window, head => head.ZoomMark, 8, 8, key);
            }

            Assert.Same(before, Document(window));
        }

        Nothing();
        Load(window, Film("f.avi", 40), Command.LoadFilm);
        window.Run(Command.ShowFilm);
        window.WaitForPictures(2);
        Nothing();

        window.Run(Command.ShowFilm);
        window.WaitForPictures(2);
        window.Run(Command.Play);
        window.WaitUntil(_ => window.Playback.IsPlaying);
        window.WaitUntil(form => !form.Head.SlideMark.Enabled && !form.Head.ZoomMark.Enabled);
        Nothing();
        window.Run(Command.Play);
        window.WaitUntil(form => form.Editor.CanEdit && form.Head.SlideMark.Enabled);
    }

    /// <summary>Without a key the marks do what the middle button does, and the right one with Ctrl, of the picture: to the camera, or in a model's mode to the view.</summary>
    [Fact]
    public void Drag_WithoutAKey_MovesTheCamera()
    {
        using var window = Opened();
        Load(window, Film("f.avi", 40), Command.LoadFilm);
        foreach (var isLens in new[] { false, true })
        {
            window.Do(form => form.Editor.WorkOn(null));
            var before = Document(window);
            var from = new Point(60, 60);
            var way = new Size((int)(8 * Scale(window)), (int)(16 * Scale(window)));
            MainFormTests.Drag(window, from, way, isLens ? RightDown : MiddleDown, isLens ? RightHeld : MiddleHeld, isLens ? TimelineHand.Ctrl : 0);
            var expected = Document(window).CameraNow;
            Assert.NotEqual(before.CameraNow, expected);
            window.Run(Command.Undo);
            Drag(window, head => isLens ? head.ZoomMark : head.SlideMark, 8, 16, 0);
            Assert.Equal((expected, "カメラの操作", before.Settings.Film), (Document(window).CameraNow, UndoName(window), Of(window, true)));
            window.Run(Command.Undo);

            window.Do(form => form.Editor.WorkOn(0));
            window.WaitForPictures(2);
            var (document, own) = (Document(window), window.Get(form => form.Session.Look?.View));
            Drag(window, head => isLens ? head.ZoomMark : head.SlideMark, 8, 16, 0);
            Assert.Same(document, Document(window));
            Assert.NotEqual(own, window.Get(form => form.Session.Look?.View));

            // What is behind the scene can be moved here, too.
            Drag(window, head => head.SlideMark, 8, 0, TimelineHand.Shift);
            Assert.Equal(before.Settings.Film.X + 40, Of(window, true).X);
            window.Run(Command.Undo);
        }
    }

    /// <summary>A view that goes with a model stands still while something behind it is dragged, where it is seen, and follows again afterwards.</summary>
    [Fact]
    public void Drag_WhileTheViewFollows_LeavesTheView()
    {
        using var window = Opened();
        Load(window, Film("f.avi", 40), Command.LoadFilm);
        window.Do(form => form.Editor.WorkOn(0));
        window.WaitForPictures(3);
        window.Run(Command.LookAtModel);
        window.Do(form => form.Editor.Do("ボーンの移動", document => PoseEdits.SetBone(document, 0, 0, new Vector3(30, 5, 0), Quaternion.Identity)));
        window.WaitForPictures(3);
        foreach (var isLens in new[] { false, true })
        {
            var before = window.Session.Pose!.Camera;
            Assert.InRange(before.Target.X, 29, 31);
            Drag(window, head => isLens ? head.ZoomMark : head.SlideMark, 8, 16, TimelineHand.Shift, letsGo: false);
            Assert.Equal(before.Target, window.Get(form => form.Session.Look!.View!.Value.Target));
            window.WaitForPictures(3);
            Assert.Equal(before.View, window.Session.Pose!.Camera.View);
            Hand(window, head => isLens ? head.ZoomMark : head.SlideMark, TimelineHand.LeftUp, 5, 5);
            Assert.True(window.Get(form => form.Panels.View.LooksAtModel && form.Session.Look!.LookAt is not null));
        }
    }

    /// <summary>The place of the mouse on a mark is none in the picture.</summary>
    [Fact]
    public void Marks_LightUpNothingInThePicture()
    {
        using var window = Opened();
        window.Do(form => form.Editor.WorkOn(0));
        window.WaitForPictures(3);
        var icon = Icon(window, DragAxis.TurnX);
        var before = Overlay();

        // There is no film to take hold of.
        Hand(window, head => head.SlideMark, TimelineHand.LeftDown, 5, 5, LeftHeld | TimelineHand.Shift);
        Hand(window, head => head.SlideMark, TimelineHand.MouseMove, icon.X, icon.Y, LeftHeld | TimelineHand.Shift);
        Assert.Same(before, Overlay());
        Hand(window, head => head.SlideMark, TimelineHand.LeftUp, icon.X, icon.Y);
        Assert.Same(before, Overlay());
        MainFormTests.Hand(window, TimelineHand.MouseMove, icon);
        Assert.NotSame(before, Overlay());

        object? Overlay() => window.Get(form => form.Session.Look!.Overlay);
    }

    /// <summary>What a board shows is the film, also when that is hidden. Here there is no board: whether it is there is said all the same.</summary>
    [Fact]
    public void Capture3_MenuAndUndo()
    {
        using var window = Opened();
        Assert.Equal((true, false), (CanRun(window, Command.Capture3), IsOn(window, Command.Capture3)));
        Assert.True(string.IsNullOrEmpty(window.Get(form => form.Menu.ItemOf(Command.Capture3).ToolTipText)));
        window.Run(Command.Capture1);
        window.Run(Command.Capture3);
        Assert.Equal((3, true, false), (Document(window).Settings.ScreenCapture, IsOn(window, Command.Capture3), IsOn(window, Command.Capture1)));
        Assert.Equal(3, EditProjects.Written(Document(window)).Settings.ScreenCapture);
        window.Run(Command.Undo);
        Assert.Equal((1, true), (Document(window).Settings.ScreenCapture, IsOn(window, Command.Capture1)));
    }

    /// <summary>A project from elsewhere has a film that is not here, hidden. The user hears of it when he wants to see it, and it comes when it is there by then.</summary>
    [Fact]
    public void Show_WhatIsNotThere_IsSaid()
    {
        var file = ProjectPlayTests.Write(_folder, "a", hasSound: false);
        var document = Formats.PmmReader.Read(new MemoryStream(File.ReadAllBytes(file)), ModelLoader.Load);
        using (var stream = File.Create(file))
        {
            PmmWriter.Write(stream, document with { Settings = document.Settings with { Film = new PmmBackground("weg.avi", 0, 0, 20, false), Picture = new PmmBackground("weg.png", 0, 0, 20, false) } });
        }

        using var window = Opened(file);
        Assert.Equal("警告なし", window.Get(form => form.Bar.Warnings.Text));
        window.Run(Command.ShowFilm);
        window.WaitUntil(form => form.WarningList.Text.Contains("weg.avi"));
        Ready(window);
        window.Run(Command.ShowFilm);
        window.Run(Command.Capture3);
        Ready(window);
        window.Run(Command.CaptureOff);
        Film("weg.avi", 40);
        Picture("weg.png", 200);
        window.Run(Command.ShowPicture);
        Ready(window);
        Assert.Equal(200, Seen(window));
        window.Run(Command.ShowFilm);
        Ready(window);
        Assert.Equal(40, Seen(window));
    }

    /// <summary>The new marks stand at the right end, as in MMD, and take the place of nothing.</summary>
    [Theory]
    [InlineData(96)]
    [InlineData(144)]
    [InlineData(192)]
    public void Marks_StandAtTheRight(int dpi)
    {
        using var window = Opened();
        window.Do(form =>
        {
            form.Rescale(dpi);
            var parts = form.Head.Controls.Cast<Control>().OrderBy(c => c.Left).ToArray();
            Assert.Equal([form.Head.ZoomMark, form.Head.SlideMark], parts[^2..]);
            Assert.Equal(Texts.AxesButton, parts[^3].Text);
            Assert.All(parts.Zip(parts.Skip(1)), pair => Assert.True(pair.First.Right <= pair.Second.Left, $"{pair.First.Name}, {pair.Second.Name}"));
            Assert.All(parts[^2..], mark => Assert.True(mark.Width == mark.Height && mark.Height == parts[^3].Height && mark.Right <= form.Head.Width));
        });
    }
}
