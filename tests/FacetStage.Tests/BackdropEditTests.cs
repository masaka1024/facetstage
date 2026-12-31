using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using static FacetStage.Tests.EditProjects;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>What is behind the scene as edits: loaded, shown and placed as MMD does it, but for the height after loading. The window is in <see cref="BackdropWindowTests"/>.</summary>
public sealed class BackdropEditTests
{
    private const string File = @"C:\背景\a.avi", Other = @"C:\背景\b.png";

    private static PmmBackground Of(PmmDocument document, bool isFilm) => isFilm ? document.Settings.Film : document.Settings.Picture;

    private static PmmDocument Sized(int width, int height) => SceneEdits.SetOutputSize(Small(), width, height);

    /// <summary>It is as wide as the output, and its middle is that of the output; MMD takes the middle of the view in its window.</summary>
    [Theory]
    [InlineData(480, 270, 320, 180, 0, 4f)]
    [InlineData(480, 270, 640, 360, 0, 2f)]
    [InlineData(480, 270, 240, 180, -120, 5.3333335f)]
    [InlineData(480, 480, 320, 180, 280, 4f)]
    [InlineData(1920, 1080, 1920, 1080, 0, 0.6666667f)]
    [InlineData(1280, 720, 1000, 563, 0, 1.28f)]    // -0.32
    [InlineData(1, 16384, 16384, 1, 10485759, 0.078125f)]    // 10485759.96
    [InlineData(16384, 1, 1, 16384, -10485759, 1280f)]
    public void Load_FillsTheWidthAndCenters(int width, int height, int pictureWidth, int pictureHeight, int y, float size)
    {
        foreach (var isFilm in new[] { true, false })
        {
            var before = Sized(width, height);
            var after = BackdropEdits.Load(before, isFilm, File, pictureWidth, pictureHeight);
            Assert.Equal(new PmmBackground(File, 0, y, size, true), Of(after, isFilm));
            Assert.Equal(before.Settings, isFilm ? after.Settings with { Film = before.Settings.Film } : after.Settings with { Picture = before.Settings.Picture });
            Assert.Same(before.Models[0], after.Models[0]);

            // Once more after somebody has moved it: as if it were new.
            Assert.Equal(Of(after, isFilm), Of(BackdropEdits.Load(BackdropEdits.Place(after, isFilm, 5, 6, 7), isFilm, File, pictureWidth, pictureHeight), isFilm));
        }
    }

    [Fact]
    public void Load_LeavesTheOtherAsItIs()
    {
        var film = BackdropEdits.Load(Small(), true, File, 320, 180);
        var both = BackdropEdits.Load(film, false, Other, 320, 180);
        Assert.Equal((film.Settings.Film, true), (both.Settings.Film, both.Settings.Picture.IsShown));
        var hidden = BackdropEdits.Show(both, true, false);
        Assert.False(BackdropEdits.Load(hidden, false, Other, 320, 180).Settings.Film.IsShown);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(-1, 10)]
    [InlineData(Project.LargestSize + 1, 10)]
    [InlineData(10, Project.LargestSize + 1)]
    public void Load_OfNoUsableSize_IsRefused(int width, int height) =>
        Assert.Contains("a.avi", Assert.Throws<EditException>(() => BackdropEdits.Load(Small(), true, File, width, height)).Message);

    /// <summary>As with models: MMD could not read the name.</summary>
    [Fact]
    public void Path_NotInCp932_IsRefused()
    {
        foreach (var file in new[] { @"C:\한국어\a.avi", @"C:\" + new string('あ', 130) + ".avi", @"\\server\share\a.avi" })
        {
            Assert.Equal(Assert.Throws<EditException>(() => ModelEdits.CheckFile(file)).Message, Assert.Throws<EditException>(() => BackdropEdits.Load(Small(), true, file, 320, 180)).Message);
        }
    }

    [Fact]
    public void Show_SavesAndReads()
    {
        var both = BackdropEdits.Load(BackdropEdits.Load(Small(), true, File, 320, 180), false, Other, 640, 360);
        foreach (var isFilm in new[] { true, false })
        {
            Assert.Same(both, BackdropEdits.Show(both, isFilm, true));
            var hidden = BackdropEdits.Show(both, isFilm, false);
            Assert.Equal((Of(both, isFilm) with { IsShown = false }, Of(both, !isFilm)), (Of(hidden, isFilm), Of(hidden, !isFilm)));
            var read = Written(hidden);
            Assert.Equal((hidden.Settings.Film, hidden.Settings.Picture), (read.Settings.Film, read.Settings.Picture));
        }

        // Where there is none, there is nothing to show or to move.
        var empty = Small();
        Assert.Same(empty, BackdropEdits.Show(empty, true, true));
        Assert.Same(empty, BackdropEdits.Place(empty, false, 1, 2, 3));
    }

    [Fact]
    public void Place_NeedsNoOtherFiles()
    {
        var loaded = BackdropEdits.Load(Small(), true, File, 320, 180);
        var placed = BackdropEdits.Place(loaded, true, -5, 6, -7.5f);
        Assert.Equal(new PmmBackground(File, -5, 6, -7.5f, true), placed.Settings.Film);
        Assert.Same(placed, BackdropEdits.Place(placed, true, -5, 6, -7.5f));
        Assert.True(Project.HaveSameFiles(loaded, placed));
        Assert.True(Project.HaveSameFiles(loaded, BackdropEdits.Show(placed, true, false)));
        Assert.False(Project.HaveSameFiles(loaded, BackdropEdits.Load(loaded, true, @"C:\背景\c.avi", 320, 180)));
        Assert.Throws<EditException>(() => BackdropEdits.Place(loaded, true, 0, 0, float.NaN));
        Assert.Throws<EditException>(() => BackdropEdits.Place(loaded, true, 0, 0, float.PositiveInfinity));
    }

    /// <summary>The same steps as in the recording, each from what MMD had before it. Only the height is another where the picture has not the shape of the output.</summary>
    [Theory]
    [InlineData("before", "after", true, "grid30.avi", 320, 180, 0, 0)]
    [InlineData("after", "after_2", false, OutputParts.Bmp, 320, 180, 0, 0)]
    [InlineData("after_2", "after_3", false, OutputParts.Bmp, 320, 180, 160, 280)]
    [InlineData("after_3", "after_4", false, OutputParts.JpegPicture, 240, 180, -122, -120)]
    [InlineData("after_4", "after_5", false, OutputParts.Png, 640, 360, 0, 0)]
    [InlineData("after_5", "after_6", true, "grid30_short_4x3.avi", 240, 180, -122, -120)]
    public void Backdrop_SavedForMmd(string from, string to, bool isFilm, string name, int width, int height, int theirY, int ourY)
    {
        var recording = OutputRecordings.Get(OutputRecipes.Backdrop);
        var (before, after) = (recording.Project(from), recording.Project(to));
        var ours = SceneEdits.SetOutputSize(before, after.View.Width, after.View.Height);
        ours = BackdropEdits.Show(ours, !isFilm, Of(after, !isFilm).IsShown);
        ours = BackdropEdits.Load(ours, isFilm, Of(after, isFilm).File.Text, width, height);
        Assert.EndsWith(name, Of(ours, isFilm).File.Text);
        Assert.Equal((theirY, ourY), (Of(after, isFilm).Y, Of(ours, isFilm).Y));
        ours = BackdropEdits.Place(ours, isFilm, 0, theirY, Of(ours, isFilm).Size);
        Assert.Empty(PmmCompare.Differences(after, Written(ours)).Except(OutputRecording.AlwaysMay));
    }

    /// <summary>All drags of the recording backdrop_mouse and of the table in its 観察.md. One step is a movement of the mouse in MMD's pixels, and those are given that MMD has counted: not the first one.</summary>
    /// <param name="view">How wide the picture in MMD's window was.</param>
    /// <param name="slip">In X: once, after 59 steps, MMD has one more.</param>
    [Theory]
    [InlineData(true, 1302, 320, 180, 0, 0, 4f, 0, -4, 9, true, -54, -27, 4.36f)]    // after
    [InlineData(true, 1302, 320, 180, -54, -27, 4.36f, 0, -4, 9, true, -108, -54, 4.719999f)]    // after_2
    [InlineData(true, 1302, 320, 180, -108, -54, 4.719999f, 0, 4, 59, true, 246, 123, 2.360002f)]    // after_3
    [InlineData(false, 1302, 320, 180, 0, 0, 2f, 0, -4, 9, true, -216, -117, 3.373203f)]    // after_4
    [InlineData(true, 1302, 320, 180, 386, 13, 2.360002f, 0, -8, 4, true, 338, -15, 2.680001f)]
    [InlineData(false, 1302, 320, 180, -48, -249, 3.373203f, 0, -4, 9, true, -264, -366, 4.746407f)]
    [InlineData(false, 1302, 320, 180, -264, -366, 4.746407f, 0, -8, 4, true, -456, -474, 5.967032f)]
    [InlineData(true, 1302, 320, 180, 338, -15, 2.680001f, 4, 0, 7, false, 478, -15, 2.680001f)]
    [InlineData(false, 1302, 320, 180, -456, -474, 5.967032f, 4, 0, 7, false, -288, -474, 5.967032f)]
    [InlineData(false, 1302, 320, 180, -288, -474, 5.967032f, 0, 4, 19, true, 168, -227, 3.068045f)]
    [InlineData(true, 1302, 320, 180, 478, -15, 2.680001f, 0, 8, 59, true, 1186, 398, -2.039999f)]
    [InlineData(true, 1302, 320, 180, 1186, 398, -2.039999f, 4, 0, 7, false, 1326, 398, -2.039999f)]
    [InlineData(false, 1302, 320, 180, 168, -227, 3.068045f, 0, 8, 59, true, 3001, 1366, -14.936183f, 1)]
    [InlineData(false, 1302, 320, 180, 3001, 1366, -14.936183f, 4, 0, 7, false, 3169, 1366, -14.936183f)]
    [InlineData(true, 732, 320, 180, 0, 0, 4f, 0, -8, 4, true, -48, -28, 4.32f)]
    [InlineData(false, 732, 320, 180, 0, 160, 4f, 0, -8, 4, true, -108, 100, 4.686251f)]
    [InlineData(true, 732, 320, 180, -48, -28, 4.32f, 4, 0, 7, false, 92, -28, 4.32f)]
    [InlineData(false, 732, 320, 180, -108, 100, 4.686251f, 4, 0, 7, false, -17, 100, 4.686251f)]
    [InlineData(false, 1302, 240, 180, 0, -122, 5.333333f, 0, -8, 4, true, -192, -266, 6.960834f)]
    [InlineData(false, 1302, 240, 180, -192, -266, 6.960834f, 4, 0, 7, false, -24, -266, 6.960834f)]
    [InlineData(true, 1302, 240, 180, 0, -122, 5.333333f, 0, -8, 4, true, -36, -150, 5.653333f)]
    [InlineData(true, 1302, 240, 180, -36, -150, 5.653333f, 4, 0, 7, false, 104, -150, 5.653333f)]
    [InlineData(false, 1302, 640, 360, 0, 0, 2f, 0, -8, 4, true, -192, -108, 2.610312f)]
    [InlineData(true, 930, 320, 180, 0, 0, 4f, 0, -8, 4, true, -48, -28, 4.32f)]
    [InlineData(false, 930, 320, 180, 0, 0, 2f, 0, -8, 4, true, -136, -76, 2.871875f)]
    [InlineData(true, 930, 320, 180, -48, -28, 4.32f, 4, 0, 7, false, 92, -28, 4.32f)]
    [InlineData(false, 930, 320, 180, -136, -76, 2.871875f, 4, 0, 7, false, -17, -76, 2.871875f)]
    public void Drag_MatchesMmd(bool isFilm, int view, int width, int height, int x, int y, float size, int right, int down, int steps, bool resizes, int toX, int toY, float toSize, int slip = 0)
    {
        var start = new PmmBackground(File, x, y, size, true);
        var drag = new BackdropDrag(start, isFilm, (width, height), view);
        for (var i = 0; i < steps; i++)
        {
            Go(drag, resizes, right, down);
        }

        var made = Made(drag, start, isFilm);
        Assert.Equal((toX - slip, toY), (made.X, made.Y));
        Assert.Equal(toSize, made.Size, 0.000005f);
    }

    /// <summary>after_5 and after_6, which go up as well: 28 pixels across and 22 up, in seven steps.</summary>
    [Fact]
    public void Drag_Slanted_MatchesMmd()
    {
        var recording = OutputRecordings.Get(OutputRecipes.BackdropMouse);
        Check("after_4", "after_5", true);
        Check("after_5", "after_6", false);

        void Check(string from, string to, bool isFilm)
        {
            var before = recording.Project(from);
            var drag = new BackdropDrag(Of(before, isFilm), isFilm, (320, 180), 1302);
            for (var i = 0; i < 7; i++)
            {
                drag.Move(4, i == 0 ? -4 : -3);
            }

            Assert.Equal(Of(recording.Project(to), isFilm), Of(drag.Change(before), isFilm));
        }
    }

    /// <summary>
    /// With one or two pixels at a time nothing is lost: as far as all the pixels say, and a picture that grows stays around its middle. MMD throws away what is less than one with each movement,
    /// and in all that was recorded of it these were of three pixels and more.
    /// </summary>
    [Theory]
    [InlineData(true, 1302)]
    [InlineData(false, 1302)]
    [InlineData(false, 930)]
    [InlineData(false, 100)]
    public void Drag_Slowly_IsNotLost(bool isFilm, int view)
    {
        var start = new PmmBackground(File, 0, 0, 4, true);
        foreach (var step in new[] { 1, 2 })
        {
            var (arrows, back, lens) = (new BackdropDrag(start, isFilm, (320, 180), view), new BackdropDrag(start, isFilm, (320, 180), view), new BackdropDrag(start, isFilm, (320, 180), view));
            for (var i = 0; i < 100; i++)
            {
                arrows.Move(step, -step);
                back.Move(i < 60 ? step : -step, 0);
                lens.Resize(-step);
            }

            var (place, size) = isFilm ? (5, 0.01) : (view * 3 / 640.0, 0.01 * view * 3 / 1024);
            Near(100 * step * place, -100 * step * place, Made(arrows, start, isFilm));
            Near(20 * step * place, 0, Made(back, start, isFilm));
            Near(-100 * step * size * 160, -100 * step * size * 90, Made(lens, start, isFilm));
        }

        static void Near(double x, double y, PmmBackground made) => Assert.True(Math.Abs(made.X - x) <= 1 && Math.Abs(made.Y - y) <= 1, $"{made.X}, {made.Y} in place of {x}, {y}");
    }

    /// <summary>From three pixels on it is cut as in MMD, whichever way they go.</summary>
    [Fact]
    public void Drag_ThreePixels_IsCut()
    {
        var start = new PmmBackground(File, 0, 0, 4, true);
        var (arrows, lens) = (new BackdropDrag(start, false, (320, 180), 930), new BackdropDrag(start, true, (320, 180), 1302));
        for (var i = 0; i < 10; i++)
        {
            arrows.Move(3, -1);
            lens.Resize(-3);
        }

        // 13.08 and 4.36, 4.8 and 2.7.
        Assert.Equal((130, -40), (Made(arrows, start, false).X, Made(arrows, start, false).Y));
        Assert.Equal((-40, -20), (Made(lens, start, true).X, Made(lens, start, true).Y));
    }

    /// <summary>However it got there: where the drag began all is as it was, to the last bit.</summary>
    [Fact]
    public void Drag_BackToTheBeginning_ChangesNothing()
    {
        var document = BackdropEdits.Load(Small(), false, Other, 317, 180);
        foreach (var resizes in new[] { true, false })
        {
            var drag = new BackdropDrag(document.Settings.Picture, false, (317, 180), 931);
            Array.ForEach([3, 5, -1, 7], step => Go(drag, resizes, step, step));
            Assert.NotSame(document, drag.Change(document));
            Array.ForEach([-14], step => Go(drag, resizes, step, step));
            Assert.Same(document, drag.Change(document));

            // Nor does it jump with what comes then.
            var anew = new BackdropDrag(document.Settings.Picture, false, (317, 180), 931);
            foreach (var step in new[] { 1, 1, 4 })
            {
                Go(drag, resizes, step, step);
                Go(anew, resizes, step, step);
                Assert.Equal(Of(anew.Change(document), false), Of(drag.Change(document), false));
            }
        }
    }

    [Fact]
    public void Drag_VeryFar_StaysANumber()
    {
        var start = new PmmBackground(File, int.MaxValue - 1, int.MinValue + 1, 1, true);
        var drag = new BackdropDrag(start, true, (16384, 16384), 5000);
        for (var i = 0; i < 10; i++)
        {
            drag.Move(30000, -30000);
        }

        Assert.Equal((int.MaxValue, int.MinValue), (Made(drag, start, true).X, Made(drag, start, true).Y));
    }

    private static void Go(BackdropDrag drag, bool resizes, int right, int down)
    {
        if (resizes)
        {
            drag.Resize(down);
        }
        else
        {
            drag.Move(right, down);
        }
    }

    private static PmmBackground Made(BackdropDrag drag, PmmBackground start, bool isFilm)
    {
        var document = Small();
        return Of(drag.Change(document with { Settings = isFilm ? document.Settings with { Film = start } : document.Settings with { Picture = start } }), isFilm);
    }
}
