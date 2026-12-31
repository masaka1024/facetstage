using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>What MMD 9.32 and MME do when they write films and show backgrounds, as formulas; 出力の働き.md says it in words.</summary>
internal static class MmdOutput
{
    /// <summary>X, Y and the size of a background are for an output that is so many pixels wide.</summary>
    public const double BackdropWidth = 1280;

    /// <summary>A background is larger by so much of a pixel of the output on each side.</summary>
    public const double BackdropBorder = 0.5;

    private const long TicksPerSecond = 10_000_000;

    /// <summary>All pictures that begin before the frame behind the last one.</summary>
    public static int Pictures(int first, int last, int rate) => (((last - first + 1) * rate) + FrameTime - 1) / FrameTime;

    /// <summary>Which frame a picture of the film shows, also between two.</summary>
    public static double FrameOf(int first, int picture, int rate) => first + ((double)picture * FrameTime / rate);

    /// <summary>Left, top, right and bottom in pixels of the output.</summary>
    public static (double Left, double Top, double Right, double Bottom) Backdrop(int x, int y, double size, int width, int height, int outputWidth)
    {
        var scale = outputWidth / BackdropWidth;
        return ((x * scale) - BackdropBorder, (y * scale) - BackdropBorder, ((x + (width * size)) * scale) + BackdropBorder, ((y + (height * size)) * scale) + BackdropBorder);
    }

    /// <summary>What a background gets when it is loaded: it fills the width, and its middle is that of the view in the window.</summary>
    /// <param name="view">Of the view in MMD's window, in the pixels that MMD counts.</param>
    public static (int X, int Y, float Size) Loaded(int width, int height, (double Width, double Height) view)
    {
        var size = (float)(BackdropWidth / width);
        return (0, (int)((view.Height - (height * size * view.Width / BackdropWidth)) / 2), size);
    }

    /// <summary>Which picture of a background film FacetStage shows at a time of the project; behind the end the last one stays.</summary>
    /// <remarks>
    /// With 30 pictures a second it is the frame without its fraction. MMD shows the one before in some places, not by the time alone; that is not copied, see BackdropFilm_FollowsTheTime.
    /// </remarks>
    public static int PictureAt(double seconds, int rate, int count) =>
        (int)Math.Min(rate == FrameTime ? (long)((seconds * rate) + Rounding) : PictureAtWholeTicks(seconds, rate), count - 1);

    /// <summary>MMD cuts the time off first; that it does so to whole ten millionths of a second is a guess. So where a picture begins with a frame, it is seen one frame later when the time of that frame is no whole number of them.</summary>
    public static long PictureAtWholeTicks(double seconds, int rate) => (long)((seconds * TicksPerSecond) + Rounding) * rate / TicksPerSecond;

    /// <summary>How an .emd names an effect: from its own folder on when that is one step up at most, else in full.</summary>
    public static string PathInEmd(string folder, string effect)
    {
        var relative = Path.GetRelativePath(folder, effect);
        return Path.IsPathRooted(relative) || relative.StartsWith(@"..\..\", StringComparison.Ordinal) ? effect : relative;
    }

    private const int FrameTime = 30;

    /// <summary>For a number that is whole but for the errors of calculating; the fractions that times of frames have are far larger.</summary>
    private const double Rounding = 0.001;
}

/// <summary>Holds the formulas of <see cref="MmdOutput"/> and the sentences of 出力の働き.md against the recordings from MMD. Each is skipped when its recording is not there.</summary>
public sealed class OutputBehaviourTests
{
    /// <summary>MMD smooths edges with 8 samples in a pixel, so an eighth is the finest that a picture tells.</summary>
    private const double EdgeTolerance = 0.13;

    private static readonly (int Width, int Height) Grid = (320, 180);

    private static OutputFile[] Films(string recording) => [.. OutputRecipes.All.Single(r => r.Name == recording).Expected.Where(f => f.Kind == ".avi" && !f.IsFree)];

    [Fact]
    public void Film_HasAllPicturesBeforeTheFrameBehindItsEnd()
    {
        foreach (var name in new[] { OutputRecipes.Film, OutputRecipes.BackdropTime, OutputRecipes.Capture3, OutputRecipes.BackdropRay })
        {
            var recording = OutputRecordings.Get(name);
            foreach (var file in Films(name).Where(f => f.Name != "film_24bit.avi"))
            {
                using var film = recording.Film(file.Name);
                Assert.True(MmdOutput.Pictures(file.First, file.Last, file.Rate) == film.Count, $"{file.Name}: {film.Count}");
                Assert.Equal((32, 0u), (film.Video.BitsPerPixel, film.Video.Compression));
            }
        }
    }

    /// <summary>TIME is that of the project. The first ELAPSEDTIME is no time of the project but one that a clock measured; with SyncInEditMode it is 0.</summary>
    [Fact]
    public void Film_TellsEffectsTheTimeOfTheProject()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Film);
        foreach (var file in Films(OutputRecipes.Film).Where(f => f.Name != "film_24bit.avi"))
        {
            using var film = recording.Film(file.Name);
            for (var i = 0; i < film.Count; i++)
            {
                var (time, elapsed, timeSync, elapsedSync) = TimeReader.Read(film.Picture(i));
                var expected = MmdOutput.FrameOf(file.First, i, file.Rate) / 30;
                Assert.Equal(expected, time!.Value, 0.0001);
                Assert.Equal(expected, timeSync!.Value, 0.0001);
                Assert.Equal(i == 0 ? 0 : 1.0 / file.Rate, elapsedSync!.Value, 0.00001);
                if (i == 0)
                {
                    Assert.InRange(elapsed!.Value, 0.05, 0.5);
                }
                else
                {
                    Assert.Equal(1.0 / file.Rate, elapsed!.Value, 0.00001);
                }
            }
        }
    }

    [Fact]
    public void Sound_IsWholeAndOnlyInAFilmFromFrameZero()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Film);
        using var wav = File.OpenRead(Path.Combine(recording.Folder, "..", OutputParts.Folder, OutputParts.Sound));
        var expected = WavReader.Read(wav);
        var (sound, pictures) = AviSound.Read(recording.PathOf("film_sound.avi"));
        Assert.Equal((61, expected.SampleRate, expected.Channels), (pictures, sound.SampleRate, sound.Channels));
        Assert.True(expected.Samples.AsSpan().SequenceEqual(sound.Samples.AsSpan()));
        Assert.Equal(-1, File.ReadAllBytes(recording.PathOf("film_sound_mid.avi")).AsSpan(0, 4096).IndexOf("auds"u8));
    }

    /// <summary>The axes and the lines of the floor are drawn into films and pictures; what the window writes over the picture and the marks of bones are not.</summary>
    [Fact]
    public void Axes_AreInTheOutputButNoMarksAndNoText()
    {
        var film = OutputRecordings.Get(OutputRecipes.Film);
        var picture = OutputRecordings.Get(OutputRecipes.Picture);
        Image First(string file)
        {
            using var reader = film.Film(file);
            return reader.Picture(1);
        }

        Assert.Equal(0, Different(First("film_30.avi"), First("film_info.avi")));
        Assert.InRange(Different(First("film_30.avi"), First("film_bones.avi")), 0, 29);
        foreach (var (plain, axes) in new[] { (First("film_30.avi"), First("film_axes.avi")), (picture.Picture("pic.bmp"), picture.Picture("pic_axes.bmp")) })
        {
            Assert.InRange(Different(plain, axes), 5000, 15000);
            Assert.Equal([0, 255, 0, 255], Pixel(axes, 240, 60));
            Assert.Equal([0, 0, 255, 255], Pixel(axes, 240, 260));
        }

        Assert.InRange(Different(picture.Picture("pic.bmp"), picture.Picture("pic_info.bmp")), 0, 1);

        // With a model chosen the picture lacks the outlines, which are all that differs; the film has them.
        Assert.InRange(Different(picture.Picture("pic.bmp"), picture.Picture("pic_bones.bmp")), 500, 1000);
    }

    /// <summary>Where nothing is drawn the fourth byte is 0, though the colour is that of the background: white or black.</summary>
    [Fact]
    public void Output_IsTransparentWhereNothingIs()
    {
        var picture = OutputRecordings.Get(OutputRecipes.Picture);
        foreach (var file in new[] { "pic.bmp", "pic.png", "pic_large.bmp", "pic_small.bmp" })
        {
            var image = picture.Picture(file);
            Assert.Equal([255, 255, 255, 0], Pixel(image, image.Width / 24, image.Height / 2));
        }

        Assert.Equal([0, 0, 0, 0], Pixel(picture.Picture("pic_black.bmp"), 20, 135));
        using var film = OutputRecordings.Get(OutputRecipes.Film).Film("film_30.avi");
        Assert.Equal([255, 255, 255, 0], Pixel(film.Picture(30), 20, 135));
        Assert.All(Enumerable.Range(0, 480), x => Assert.Equal(255, Pixel(OutputRecordings.Get(OutputRecipes.Backdrop).Picture("pic_film.bmp"), x, 135)[3]));
    }

    /// <summary>MMD calculates in steps of a sixtieth of a second, and a film from the middle begins at rest.</summary>
    [Fact]
    public void Physics_IsTheSameWithTwiceThePictures()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Film);
        var runs = MotionLog.Read(recording.PathOf(@"run\motion.bin")).Runs();
        var (slow, fast) = (runs.First(r => r.Count == 61), runs.First(r => r.Count == 122));
        foreach (var (i, frame) in slow.Index())
        {
            Assert.Equal(Swing(frame), Swing(fast[2 * i]), 0.001);
        }

        // From frame 20 on: straight below the support, while in the film from 0 it swings there.
        var middle = runs.First(r => r.Count == 22 && Math.Abs(r[1].Time - (20 / 30f)) < 0.001f);
        Assert.Equal(0, Swing(middle[1]), 0.001);
        Assert.True(Math.Abs(Swing(slow[20])) > 0.2);

        // The sine of the angle of the bone with the weight. The bone behind it is no measure: it follows one picture later, so it depends on the rate.
        static float Swing(MotionFrame frame) => frame.Models[0].Bones[2].M12;
    }

    [Fact]
    public void Backdrop_LiesWhereTheNumbersSay()
    {
        var place = OutputRecordings.Get(OutputRecipes.BackdropPlace);
        foreach (var (i, (film, picture)) in OutputScenes.Placed.Index())
        {
            Check(place.Picture($"pic_{i + 1}_film.bmp"), film, Grid);
            Check(place.Picture($"pic_{i + 1}_picture.bmp"), picture, Grid);
        }

        // The numbers grow with the output, and only its width counts.
        Check(place.Picture("pic_6_picture_large.bmp"), OutputScenes.Placed[5].Picture, Grid);
        var backdrop = OutputRecordings.Get(OutputRecipes.Backdrop);
        Check(backdrop.Picture("pic_film_square.bmp"), (0, 0, 4), Grid);
        Check(backdrop.Picture("pic_picture_square.bmp"), (0, 160, 4), Grid);
        var time = OutputRecordings.Get(OutputRecipes.BackdropTime);
        Check(time.Picture("pic_60_7.bmp"), OutputScenes.Usual, (OutputParts.Film60.Width, OutputParts.Film60.Height));
        Check(time.Picture("pic_short_7.bmp"), OutputScenes.Usual, (OutputParts.FilmShort.Width, OutputParts.FilmShort.Height));

        static void Check(Image image, (int X, int Y, float Size) at, (int Width, int Height) of)
        {
            var (left, top, right, bottom) = MmdOutput.Backdrop(at.X, at.Y, at.Size, of.Width, of.Height, image.Width);

            // Near the corner left above, where no model stands.
            var (x, y) = ((int)Math.Max(left, 0) + 24, (int)Math.Max(top, 0) + 24);
            Edges(Enumerable.Range(0, image.Width).Select(i => Pixel(image, i, y)[3]), left, right);
            Edges(Enumerable.Range(0, image.Height).Select(i => Pixel(image, x, i)[3]), top, bottom);
        }

        static void Edges(IEnumerable<byte> line, double begin, double end)
        {
            var alpha = line.ToArray();
            var (first, last) = (Array.IndexOf(alpha, (byte)255), Array.LastIndexOf(alpha, (byte)255));
            Assert.Equal(Math.Max(begin, 0), first - (first > 0 ? alpha[first - 1] / 255.0 : 0), EdgeTolerance);
            Assert.Equal(Math.Min(end, alpha.Length), last + 1 + (last + 1 < alpha.Length ? alpha[last + 1] / 255.0 : 0), EdgeTolerance);
        }
    }

    /// <summary>The view was 1628 x 916 pixels on a screen of 125%, as the recording notes.</summary>
    [Fact]
    public void Backdrop_FillsTheWidthWhenLoaded()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Backdrop);
        var (width, height) = (1628 / 1.25, 916 / 1.25);
        Check("after", d => d.Film, 320, 180);
        Check("after_2", d => d.Picture, 320, 180);
        Check("after_3", d => d.Picture, 320, 180);
        Check("after_4", d => d.Picture, 240, 180);
        Check("after_5", d => d.Picture, 640, 360);
        Check("after_6", d => d.Film, 240, 180);

        void Check(string file, Func<PmmSettings, PmmBackground> of, int pictureWidth, int pictureHeight)
        {
            var project = recording.Project(file);
            var scale = Math.Min(width / project.View.Width, height / project.View.Height);
            var background = of(project.Settings);
            Assert.True(background.IsShown);
            Assert.Equal(MmdOutput.Loaded(pictureWidth, pictureHeight, (project.View.Width * scale, project.View.Height * scale)), (background.X, background.Y, background.Size));
        }
    }

    /// <summary>What lies over what: the background, the shadow on the ground, accessories and models. Black takes away the white only, and a film hides a picture.</summary>
    [Fact]
    public void Backdrop_IsBehindEverything()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Backdrop);
        Image Of(string name) => recording.Picture($"pic_{name}.bmp");
        Assert.Equal(0, Different(Of("film"), Of("film_black")));
        Assert.Equal(0, Different(Of("picture"), Of("picture_black")));
        Assert.Equal(0, Different(Of("film"), Of("both")));

        // The opacity of a film is not used, that of a picture is.
        Assert.Equal(0, Different(Of("film"), Of("film_32bit")));
        var opacity = Of("picture_opacity");
        Assert.Equal([255, 255, 255, 0], Pixel(opacity, 390, 15));
        Assert.Equal(128, Pixel(opacity, 270, 15)[3]);

        // Whatever covers the white wholly covers the film as well.
        var (none, film) = (Of("none"), Of("film"));
        var covered = Enumerable.Range(0, none.Width * none.Height).Where(i => none.Rgba[(i * 4) + 3] == 255).ToList();
        Assert.True(covered.Count > 5000);
        Assert.All(covered, i => Assert.True(none.Rgba.AsSpan(i * 4, 4).SequenceEqual(film.Rgba.AsSpan(i * 4, 4))));
    }

    /// <summary>
    /// Films of 24 and 60 pictures a second: all as <see cref="MmdOutput.PictureAt"/> says. Of those with 30 MMD shows the one before in two places, and FacetStage does not: from the second picture on
    /// when it writes 30 pictures a second, and where the cut off time makes it so when it writes 60. In the window it shows the picture with the number of the frame.
    /// </summary>
    [Fact]
    public void BackdropFilm_FollowsTheTime()
    {
        var recording = OutputRecordings.Get(OutputRecipes.BackdropTime);
        foreach (var file in Films(OutputRecipes.BackdropTime))
        {
            var part = PartOf(file.Name);
            using var film = recording.Film(file.Name);
            for (var i = 0; i < film.Count; i++)
            {
                var seconds = MmdOutput.FrameOf(file.First, i, file.Rate) / 30;
                var expected = (part.Rate, file.Rate) switch
                {
                    (30, 30) => Math.Min(file.First + i - (i > 0 ? 1 : 0), part.Count - 1),
                    (30, _) => (int)Math.Min(MmdOutput.PictureAtWholeTicks(seconds, part.Rate), part.Count - 1),
                    _ => MmdOutput.PictureAt(seconds, part.Rate, part.Count),
                };
                var actual = Number(film.Picture(i), part);
                Assert.True(expected == actual, $"{file.Name} {i}: {actual}, {expected}");
                Assert.InRange(MmdOutput.PictureAt(seconds, part.Rate, part.Count) - actual, 0, part.Rate == 30 ? 1 : 0);
            }
        }

        foreach (var name in new[] { "24", "60", "short" })
        {
            foreach (var frame in new[] { 3, 7, 45 })
            {
                var part = PartOf("_" + name);
                Assert.Equal(MmdOutput.PictureAt(frame / 30.0, part.Rate, part.Count), Number(recording.Picture($"pic_{name}_{frame}.bmp"), part));
            }
        }

        // The bar code where it has to be; to look for the grid in five hundred pictures takes far longer.
        static int Number(Image image, GridFilm part)
        {
            var (left, top, right, bottom) = MmdOutput.Backdrop(OutputScenes.Usual.X, OutputScenes.Usual.Y, OutputScenes.Usual.Size, part.Width, part.Height, image.Width);
            var y = (int)(top + ((bottom - top) * (GridPicture.CodeRows[0] + 0.5) / GridPicture.Rows));
            var cells = Enumerable.Range(0, GridPicture.CodeCells).Select(i =>
                Pixel(image, (int)(left + ((right - left) * (GridPicture.CodeFirstColumn + ((i + 0.5) * GridPicture.CodeColumns / GridPicture.CodeCells)) / GridPicture.Columns)), y)).ToList();
            Assert.Equal([255, 0, 255, 255], cells[0]);
            Assert.Equal([0, 255, 255, 255], cells[^1]);
            return cells[1..^1].Aggregate(0, (number, c) => (number * 2) + (c[0] > 127 ? 1 : 0));
        }

        static GridFilm PartOf(string file) => file.Contains("_24", StringComparison.Ordinal) ? OutputParts.Film24 : file.Contains("_60", StringComparison.Ordinal) ? OutputParts.Film60 : OutputParts.FilmShort;
    }

    /// <summary>The rule for 30 pictures a second does not depend on how many are written, and errors of calculating do not show.</summary>
    [Fact]
    public void BackdropFilm_Of30_ShowsThePictureOfTheFrame()
    {
        for (var frame = 0; frame < 20000; frame++)
        {
            Assert.Equal(frame, MmdOutput.PictureAt(frame / 30.0, 30, 100_000));
            Assert.Equal(frame, MmdOutput.PictureAt(((2 * frame) + 1) / 60.0, 30, 100_000));
        }
    }

    /// <summary>The board of screen.bmp has the picture of the film that belongs to this moment, also when the film is not shown; without a film it is black.</summary>
    [Fact]
    public void Capture3_ShowsTheFilmAlone()
    {
        var inside = (OutputScenes.Board.Left + 3, OutputScenes.Board.Top + 3, OutputScenes.Board.Width - 6, OutputScenes.Board.Height - 6);
        var recording = OutputRecordings.Get(OutputRecipes.Capture3);
        int?[] pictures = [10, 10, 11, 12, 13];
        foreach (var name in new[] { "capture3_film", "capture3_hidden", "capture3_with_picture", "capture1_film" })
        {
            using var film = recording.Film(name + ".avi");
            var all = Enumerable.Range(0, film.Count).Select(film.Picture).ToList();

            // Mode 1 shows the output before this one.
            Assert.Equal(name == "capture1_film" ? [10, .. pictures[..^1]] : pictures, all.Select(p => GridReader.Find(p, inside)?.Number));
            Assert.Equal(name switch { "capture3_hidden" => new int?[5], "capture3_with_picture" => [201, 201, 201, 201, 201], _ => pictures }, all.Select(p => GridReader.Find(p, without: OutputScenes.Board)?.Number));
        }

        using var none = OutputRecordings.Get(OutputRecipes.Capture3None).Film("capture3_no_film.avi");
        Assert.Equal([0, 0, 0, 255], Pixel(none.Picture(4), 240, 124));
    }

    /// <summary>The sky of ray-mmd hides the background wholly. Without one the background is there, in the colours that ray-mmd makes of it.</summary>
    [Fact]
    public void Ray_ShowsABackgroundOnlyWithoutSky()
    {
        var recording = OutputRecordings.Get(OutputRecipes.BackdropRay);
        Image Last(string name)
        {
            using var film = recording.Film($"ray_{name}.avi");
            return film.Picture(film.Count - 1);
        }

        Assert.Equal(0, Different(Last("sky_none"), Last("sky_film")));
        Assert.Equal(0, Different(Last("sky_none"), Last("sky_picture")));
        Assert.True(Different(Last("nosky_none"), Last("nosky_film")) > 100_000);
        var picture = Last("nosky_picture");
        Assert.InRange(Pixel(picture, 20, 10)[0], 235, 255);
        Assert.InRange(Pixel(picture, 300, 200)[0], 0, 3);
    }

    /// <summary>One change after the other in the window, and what it does to the .emm.</summary>
    [Fact]
    public void Emm_SaysWhatWasChanged()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Assign);
        string[] Lines(string file) => Cp932.Encoding.GetString(File.ReadAllBytes(recording.PathOf(file + ".emm"))).ReplaceLineEndings("\n").Split('\n');
        string Changes(int from, int to)
        {
            var (before, after) = (Lines(Name(from)), Lines(Name(to)));
            return string.Join(" ", Section(before).Except(Section(after)).Select(l => "-" + l).Concat(Section(after).Except(Section(before)).Select(l => "+" + l)));
        }

        Assert.Equal("-Effect:Pmd2=none +Effect:Pmd2=red.fx +Effect:Pmd2.show=true", Changes(1, 2));
        Assert.Equal("+Effect:Pmd2[2]=green.fx", Changes(2, 3));
        Assert.Equal("+Effect:Pmd2[4].show=false", Changes(3, 4));
        Assert.Equal("-Effect:Pmd2.show=true +Effect:Pmd2.show=false", Changes(4, 5));
        Assert.Equal("", Changes(4, 6));
        Assert.Equal("-Effect:Pmd2=red.fx +Effect:Pmd2=none", Changes(6, 7));
        Assert.Equal("-Effect:Pmd2.show=true", Changes(7, 8));
        Assert.Equal("-Effect:Default=none +Effect:Default=blue.fx", Changes(8, 9));
        Assert.Equal("-Effect:Pmd3=none +Effect:Pmd3=blue.fx", Changes(9, 10));
        Assert.Equal("-Effect@MapA(1):Pmd2=none +Effect@MapA(1):Pmd2=yellow.fx +Effect@MapA(1):Pmd2.show=true", Changes(10, 11));
        Assert.Equal("-Effect@MapA(1):Pmd2=yellow.fx -Effect@MapA(1):Pmd2.show=true +Effect@MapZ:Pmd2.show=false +Effect@MapA(1):Pmd2=none", Changes(11, 12));
        Assert.Equal(Lines("after_12"), Lines("assign_saved"));

        // Two targets with one name: the second in the file has a number, and only the owner tells them apart.
        Assert.Equal([("main", ""), ("MapM", "Acs1"), ("MapA", "Acs5@MapM"), ("MapZ", "Acs1"), ("MapA(1)", "Acs5")], recording.Assignments("after").Tabs.Select(t => (t.Name, t.Owner)));

        static string Name(int number) => number == 1 ? "after" : $"after_{number}";

        static IEnumerable<string> Section(string[] lines)
        {
            var section = "";
            foreach (var line in lines.Where(l => l.Length > 0))
            {
                if (line[0] == '[')
                {
                    section = line[1..^1];
                }
                else if (section.StartsWith("Effect", StringComparison.Ordinal))
                {
                    var parts = line.Split(" = ");
                    yield return $"{section}:{parts[0]}={Path.GetFileName(parts[1])}";
                }
            }
        }
    }

    [Fact]
    public void Emd_NamesEffectsFromItsOwnFolder()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Emd);
        var files = OutputRecipes.All.Single(r => r.Name == OutputRecipes.Emd).Expected.Where(f => f.Kind == ".emd").Select(f => f.Name).ToList();
        Assert.Equal(15, files.Count);
        foreach (var file in files)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(recording.PathOf(file)))!;
            foreach (var effect in Effects(file).Where(l => l.Value.EndsWith(".fx", StringComparison.Ordinal)).Select(l => l.Value))
            {
                Assert.Equal(MmdOutput.PathInEmd(folder, Path.GetFullPath(Path.Combine(folder, effect))), effect);
            }
        }

        Assert.Equal([("Obj", "none")], Effects("emd_none.emd"));
        Assert.Equal([("Obj", @"..\部品\green.fx"), ("Obj.show", "false"), ("Obj[2]", @"..\部品\red.fx"), ("Obj[4].show", "false")], Effects("emd_hidden.emd"));

        // Nothing of the effect in an offscreen tab.
        Assert.Equal(Effects("emd_part_hidden.emd"), Effects("emd_offscreen.emd"));

        (string Key, string Value)[] Effects(string file)
        {
            var lines = Cp932.Encoding.GetString(File.ReadAllBytes(recording.PathOf(file))).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(["[Info]", "Version = 3", "[Effect]"], lines[..3]);
            return [.. lines[3..].Select(l => l.Split(" = ")).Select(l => (l[0], l[1]))];
        }
    }

    /// <summary>The .emd beside a model counts before the .fx, and the .emm before both, but line by line: what the .emm does not mention stays as the .emd has it.</summary>
    [Fact]
    public void Emd_IsReadBeforeTheFxAndBelowTheEmm()
    {
        var recording = OutputRecordings.Get(OutputRecipes.EmdBeside);
        foreach (var file in new[] { "after", "after_2", "after_3" })
        {
            var main = recording.Assignments(file).Tabs[0];
            Assert.Equal(["only_fx.fx", "green.fx", "yellow.fx", "green.fx", "yellow.fx", file == "after" ? null : file == "after_2" ? "red.fx" : "magenta.fx"],
                main.Entries.Select(e => e.File is null ? null : Path.GetFileName(e.File)));
            Assert.Equal([(int?)null, null, 5, null, 5, null], main.Entries.Select(e => e.Material));
            Assert.Equal([null, true, null, true, null, null], main.Entries.Select(e => e.IsShown));
        }

        Assert.DoesNotContain(recording.Assignments("before_3").Tabs[0].Entries, e => e.Material is not null);
        var picture = recording.Picture("pic_named_emm.bmp");
        Assert.Equal([255, 255, 0, 255], Pixel(picture, 307, 112));
        Assert.Equal([255, 255, 0, 255], Pixel(picture, 307, 150));
        Assert.Equal([255, 0, 255, 255], Pixel(picture, 200, 112));
    }

    private static byte[] Pixel(Image image, int x, int y) => image.Rgba.AsSpan(((y * image.Width) + x) * 4, 4).ToArray();

    /// <summary>How many pixels differ below the bars with the times, as the first of these comes from a clock.</summary>
    private static int Different(Image first, Image second)
    {
        Assert.Equal((first.Width, first.Height), (second.Width, second.Height));
        const int bars = 27;
        return Enumerable.Range(first.Width * bars, first.Width * (first.Height - bars)).Count(i => !first.Rgba.AsSpan(i * 4, 4).SequenceEqual(second.Rgba.AsSpan(i * 4, 4)));
    }
}
