using System.Collections.Immutable;
using FacetStage.Compare;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>Films and still pictures behind the scene, against the recordings from MMD and by themselves. What needs a codec is in BackdropFilmTests.</summary>
[Collection(GpuCollection.Name)]
public sealed class BackdropTests(GpuFixture gpu, FilmShaders shaders) : IClassFixture<FilmShaders>
{
    /// <summary>Limits with MMD's own look and with ray-mmd, of 255.</summary>
    private const double MostMean = 2, MostRayMean = 3, MostBlock = 12;

    private const int Width = 480, Height = 270;

    private static readonly PmmBackground None = new("", 0, 0, 1, false);

    internal static string Part(string name) => Path.GetFullPath(Path.Combine(OutputRecordings.Folder!, OutputParts.Folder, name));

    /// <summary>The project with other settings, as if they had been in its file.</summary>
    internal static Project Open(string path, Func<PmmSettings, PmmSettings> change)
    {
        var loader = new ProjectLoader(path, new AssetLocator(PmmFiles.Recording, path));
        var document = loader.ReadDocument();
        return loader.Build(document with { Settings = change(document.Settings) });
    }

    private static Project Open(string path, PmmBackground? film, PmmBackground? picture, bool isBlack = false) =>
        Open(path, s => s with { Film = film ?? None, Picture = picture ?? None, HasBlackBackground = isBlack });

    private Image Draw(Project project, double frame, int width = Width, int height = Height, IBackdropFilms? films = null, List<string>? warnings = null, bool antialiases = true)
    {
        using var own = new BackdropFilms();
        var player = new ProjectPlayer(project) { Size = (width, height), Options = PlayOptions.Usual with { Antialiases = antialiases } };
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films ?? own, KeepsLog = false };
        var image = Read(gpu.Gpu, renderer.Render(player.Evaluate(frame, playing: true)));
        warnings?.AddRange(renderer.Warnings);
        return image;
    }

    /// <summary>With its opacity.</summary>
    internal static Image Read(Gpu gpu, GpuTexture texture)
    {
        var pixels = gpu.ReadBack(texture);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        }

        return new Image(texture.Width, texture.Height, pixels);
    }

    /// <summary>Within the limits of 255, and with nearly the same opacity. What neither picture shows does not count for the mean, as it would hide much.</summary>
    internal static void Check(string name, Image expected, Image actual, double mean = MostMean)
    {
        var mask = Enumerable.Range(0, expected.Width * expected.Height).Select(p => expected.Rgba[(p * 4) + 3] > 0 || actual.Rgba[(p * 4) + 3] > 0).ToArray();
        var result = ImageCompare.Compare(expected, actual, mask);
        var opacity = Enumerable.Range(0, mask.Length).Average(p => (double)Math.Abs(expected.Rgba[(p * 4) + 3] - actual.Rgba[(p * 4) + 3]));
        TestContext.Current.TestOutputHelper!.WriteLine($"{name}: mean {result.MaskedMean:F3}, worst block {result.WorstBlock:F2}, opacity {opacity:F3}");
        Assert.True(result.MaskPixels > 500 && result.MaskedMean <= mean && result.WorstBlock <= MostBlock && opacity < 1, $"{name}: {result}, opacity {opacity:F3}");
    }

    [Theory]
    [InlineData("none", null, null)]
    [InlineData("black", null, null)]
    [InlineData("film", "grid30.avi", null)]
    [InlineData("film_black", "grid30.avi", null)]
    [InlineData("picture", null, "grid.bmp")]
    [InlineData("picture_black", null, "grid.bmp")]
    [InlineData("both", "grid30.avi", "grid.bmp")]
    [InlineData("both_large", "grid30.avi", "grid.bmp", 960, 540)]
    [InlineData("film_square", "grid30.avi", null, 480, 480)]
    [InlineData("picture_square", null, "grid.bmp", 480, 480, 160)]
    [InlineData("picture_4x3", null, "grid_4x3.jpg", 480, 270, -122, 16 / 3f)]
    [InlineData("picture_opacity", null, "grid_opacity.png", 480, 270, 0, 2f)]
    [InlineData("film_4x3", "grid30_short_4x3.avi", null, 480, 270, -122, 16 / 3f)]
    [InlineData("film_32bit", "grid30_32bit.avi", null)]
    public void Backdrop_MatchesMmd(string name, string? film, string? picture, int width = Width, int height = Height, int y = 0, float size = 4)
    {
        var recording = OutputRecordings.Get(OutputRecipes.Backdrop);
        PmmBackground? Behind(string? file) => file is null ? null : new PmmBackground(Part(file), 0, y, size, true);
        var project = Open(recording.PathOf("before.pmm"), Behind(film), Behind(picture), name.Contains("black", StringComparison.Ordinal));
        var warnings = new List<string>(project.Warnings);

        Check(name, recording.Picture($"pic_{name}.bmp"), Draw(project, 0, width, height, warnings: warnings));

        Assert.Empty(warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>Everywhere and in all sizes, also smaller than the file: there MMD's still pictures come from smaller levels.</summary>
    [Fact]
    public void Backdrop_Place_MatchesMmd()
    {
        var recording = OutputRecordings.Get(OutputRecipes.BackdropPlace);
        for (var i = 1; i <= OutputScenes.Placed.Length; i++)
        {
            var file = recording.PathOf(i == 1 ? "before.pmm" : $"before_{i}.pmm");
            var film = Open(file, s => s with { Picture = s.Picture with { IsShown = false } });
            var picture = Open(file, s => s with { Film = s.Film with { IsShown = false } });
            Check($"{i} film", recording.Picture($"pic_{i}_film.bmp"), Draw(film, 0));
            Check($"{i} picture", recording.Picture($"pic_{i}_picture.bmp"), Draw(picture, 0));
            if (i == OutputScenes.Placed.Length)
            {
                Check($"{i} large", recording.Picture($"pic_{i}_picture_large.bmp"), Draw(picture, 0, 960, 540));
            }
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>The pictures of films with 24, 30 and 60 a second in the window of MMD; that with 30 has ended at frame 45.</summary>
    [Theory]
    [InlineData("24", "before.pmm")]
    [InlineData("60", "before_2.pmm")]
    [InlineData("short", "before_3.pmm")]
    public void Backdrop_Time_MatchesMmd(string name, string file)
    {
        var recording = OutputRecordings.Get(OutputRecipes.BackdropTime);
        var project = ProjectFiles.Open(recording.PathOf(file));
        foreach (var frame in new[] { 3, 7, 45 })
        {
            Check($"{name} {frame}", recording.Picture($"pic_{name}_{frame}.bmp"), Draw(project, frame));
        }

        gpu.CheckDebugLayer();
    }

    private FilmResult Export(Project project, FilmPlan plan, string file, FilmExporter? exporter = null) => (exporter ?? new FilmExporter { Shaders = shaders.Cache, KeepsAwake = static () => new TempFolder() })
        .Run(gpu.Gpu, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), file, _ => { }, TestContext.Current.CancellationToken);

    /// <summary>ray-mmd gathers light over some pictures, so the last ones of short films are compared.</summary>
    [Theory]
    [InlineData("nosky_film")]
    [InlineData("nosky_picture")]
    [InlineData("nosky_none")]
    [InlineData("sky_film")]
    [InlineData("sky_picture")]
    [InlineData("sky_none")]
    public void Backdrop_Ray_MatchesMmd(string name)
    {
        var recording = OutputRecordings.Get(OutputRecipes.BackdropRay);
        using var folder = new TempFolder();
        var project = Open(recording.PathOf(name.StartsWith("nosky", StringComparison.Ordinal) ? "before_2.pmm" : "before.pmm"), s => s with
        {
            Film = s.Film with { IsShown = name.EndsWith("film", StringComparison.Ordinal) }, Picture = s.Picture with { IsShown = name.EndsWith("picture", StringComparison.Ordinal) },
        });
        var plan = new FilmPlan(0, 5, 30, Width, Height, false, true);
        var result = Export(project, plan, Path.Combine(folder.Path, "a.avi"));
        Assert.Equal((FilmEnd.Done, null), (result.End, result.Error));

        using var theirs = recording.Film($"ray_{name}.avi");
        using var ours = new OutputFilm(result.File!);

        // As in all exports with 30 a second MMD is one picture of the film late there.
        var late = name == "nosky_film" ? 1 : 0;
        Check(name, theirs.Picture(theirs.Count - 1), ours.Picture(ours.Count - 1 - late), MostRayMean);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The board in the middle has the film of this moment, whether that is shown or not, and never the still picture; black without a film. MMD is one picture of the film late from the second on, which is not
    /// copied, so ours is compared with its next one there; without the pointer at the lower edge, which is not late.
    /// </summary>
    [Theory]
    [InlineData("capture3_film", true, false)]
    [InlineData("capture3_hidden", false, false)]
    [InlineData("capture3_with_picture", false, true)]
    [InlineData("capture3_no_film", false, true)]
    public void Capture3_MatchesMmd(string name, bool showsFilm, bool showsPicture)
    {
        var recording = OutputRecordings.Get(name == "capture3_no_film" ? OutputRecipes.Capture3None : OutputRecipes.Capture3);
        using var folder = new TempFolder();
        var project = Open(recording.PathOf("before.pmm"), s => s with { Film = s.Film with { IsShown = showsFilm }, Picture = s.Picture with { IsShown = showsPicture } });
        Assert.Equal(3, project.Document.Settings.ScreenCapture);
        var result = Export(project, new FilmPlan(10, 14, 30, Width, Height, false, true), Path.Combine(folder.Path, "a.avi"));
        Assert.Equal((FilmEnd.Done, null), (result.End, result.Error));
        Assert.Empty(result.Warnings);

        var inside = (OutputScenes.Board.Left + 3, OutputScenes.Board.Top + 3, OutputScenes.Board.Width - 6, OutputScenes.Board.Height - 6);
        using var theirs = recording.Film(name + ".avi");
        using var ours = new OutputFilm(result.File!);
        for (var i = 0; i < 5; i++)
        {
            // Nothing is late in the whole first picture, without a film, and below the board where no film is seen.
            if (i == 0 || name == "capture3_no_film")
            {
                Check($"{name} {i} whole", theirs.Picture(i), ours.Picture(i));
            }
            else if (!showsFilm)
            {
                Check($"{name} {i} below", Rows(theirs.Picture(i), Pointer, Height), Rows(ours.Picture(i), Pointer, Height));
            }

            if (i < 4 && name != "capture3_no_film")
            {
                Check($"{name} {i} above", Rows(theirs.Picture(i + 1), 0, Pointer), Rows(ours.Picture(i), 0, Pointer));
            }

            Assert.Equal(name == "capture3_no_film" ? null : 10 + i, GridReader.Find(ours.Picture(i), inside)?.Number);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// With mode 1 the board shows the whole picture before, and so also the film behind it. In that the pointer is seen once more, in the lower part of the board, which is not compared.
    /// Neither is all of the first picture: deep within its boards MMD has something else, with the pointer elsewhere. ASSUMED: that this is what its window showed before the film, of which there is no recording.
    /// </summary>
    [Fact]
    public void Capture1_ShowsTheFilm_AsMmdDoes()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Capture3);
        using var folder = new TempFolder();
        var project = Open(recording.PathOf("before.pmm"), s => s with { Film = s.Film with { IsShown = true }, Picture = s.Picture with { IsShown = false }, ScreenCapture = 1 });
        var result = Export(project, new FilmPlan(10, 14, 30, Width, Height, false, true), Path.Combine(folder.Path, "a.avi"));
        Assert.Equal((FilmEnd.Done, null), (result.End, result.Error));
        Assert.Empty(result.Warnings);

        const int PointerInBoard = 170;
        var inside = (OutputScenes.Board.Left + 3, OutputScenes.Board.Top + 3, OutputScenes.Board.Width - 6, OutputScenes.Board.Height - 6);
        using var theirs = recording.Film("capture1_film.avi");
        using var ours = new OutputFilm(result.File!);
        for (var i = 0; i < 5; i++)
        {
            Check($"capture1 {i} below", Rows(theirs.Picture(i), Pointer, Height), Rows(ours.Picture(i), Pointer, Height));
            Assert.Equal(Math.Max(9 + i, 10), GridReader.Find(ours.Picture(i), inside)?.Number);
            if (i < 4)
            {
                Check($"capture1 {i} above", Rows(theirs.Picture(i + 1), 0, PointerInBoard), Rows(ours.Picture(i), 0, PointerInBoard));
            }
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>From here on down is the pointer, which shows the frame.</summary>
    private const int Pointer = 224;

    private static Image Rows(Image image, int from, int to) => new(image.Width, to - from, image.Rgba[(image.Width * from * 4)..(image.Width * to * 4)]);

    /// <summary>As small as a film can be here: each picture has one colour, which says its number.</summary>
    /// <param name="isAllKeys">Else only the first is one, so all before a picture are needed for it.</param>
    internal static string WriteFilm(TempFolder folder, string name, int count, int rate = 30, int side = 64, bool isAllKeys = true)
    {
        var video = AviVideo.Uncompressed(side, side, 24, rate, 1);
        var file = Path.Combine(folder.Path, name);
        using var writer = new AviWriter(File.Create(file), video, null, count);
        var picture = new byte[AviFormat.PictureSize(video)];
        for (var i = 0; i < count; i++)
        {
            Array.Fill(picture, (byte)(i * 4));
            writer.Add(picture, isAllKeys || i == 0);
        }

        writer.Finish();
        return file;
    }

    /// <summary>An empty project with this film over the whole output.</summary>
    internal static Project Empty(TempFolder folder, string? film, bool isShown = true, string? picture = null)
    {
        var path = folder.Write("p.pmm", PmmWriter.Write(new Motions.Project { Width = 64, Height = 64 }));
        return Open(path, film is null ? null : new PmmBackground(film, 0, 0, 20, isShown), picture is null ? null : new PmmBackground(picture, 0, 0, 20, isShown));
    }

    /// <summary>However slowly the film is read, each picture that is written has the right one behind it.</summary>
    [Fact]
    public void Export_WaitsForTheFilm()
    {
        using var folder = new TempFolder();
        var project = Empty(folder, WriteFilm(folder, "f.avi", 40, rate: 60));
        var read = 0;
        var plan = new FilmPlan(3, 12, 30, 64, 64, false, true);
        var exporter = new FilmExporter { Shaders = shaders.Cache, KeepsAwake = static () => new TempFolder(), ReadingBackdrop = _ => { Interlocked.Increment(ref read); Thread.Sleep(40); } };

        var result = Export(project, plan, Path.Combine(folder.Path, "a.avi"), exporter);

        Assert.Equal((FilmEnd.Done, null, 10), (result.End, result.Error, result.Pictures));
        Assert.Empty(result.Warnings);
        Assert.True(read >= 10);
        using var film = new OutputFilm(result.File!);
        for (var i = 0; i < film.Count; i++)
        {
            Assert.Equal(MmdOutput.PictureAt((3 + i) / 30.0, 60, 40) * 4, film.Picture(i).Rgba[(32 * 64 + 32) * 4]);
        }

        // The film is let go of when all is done.
        File.Delete(Path.Combine(folder.Path, "f.avi"));
        gpu.CheckDebugLayer();
    }

    /// <summary>The first picture of this film needs fifty of the one behind the scene. Nobody waits for them who does not want the film any more.</summary>
    [Fact]
    public void Export_Cancelled_WhileTheFilmIsRead()
    {
        using var folder = new TempFolder();
        var project = Empty(folder, WriteFilm(folder, "f.avi", 60, isAllKeys: false));
        using var cancel = new CancellationTokenSource();
        var last = 0;
        var exporter = new FilmExporter
        {
            Shaders = shaders.Cache, KeepsAwake = static () => new TempFolder(), ReadingBackdrop = i =>
            {
                Volatile.Write(ref last, i);
                if (i == 5)
                {
                    cancel.Cancel();
                }
            },
        };
        var plan = new FilmPlan(50, 55, 30, 64, 64, false, true);

        var result = exporter.Run(gpu.Gpu, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), Path.Combine(folder.Path, "a.avi"), _ => { }, cancel.Token);

        Assert.Equal((FilmEnd.Cancelled, 0, 5), (result.End, result.Pictures, last));
        File.Delete(Path.Combine(folder.Path, "f.avi"));
    }

    /// <summary>Also a film that is only for a board, or that is switched off: it can be switched on again.</summary>
    [Theory]
    [InlineData("f.avi", true)]
    [InlineData("f.avi", false)]
    [InlineData("b.bmp", true)]
    [InlineData("b.bmp", false)]
    public void Export_OverTheBackdrop_IsRefused(string over, bool isShown)
    {
        using var folder = new TempFolder();
        var file = folder.Write("b.bmp", [1, 2, 3]);
        var project = Empty(folder, WriteFilm(folder, "f.avi", 3), isShown, file);
        var target = Path.Combine(folder.Path, over);
        var before = File.ReadAllBytes(target);

        Assert.Equal(FilmEnd.Failed, Export(project, new FilmPlan(0, 1, 30, 64, 64, false, true), target).End);

        Assert.Equal(before, File.ReadAllBytes(target));
    }

    /// <summary>
    /// Not one pixel is another one when backgrounds are there but not shown, or have no size that can be drawn; and nothing is read for them. This does not compare with the program from before there were backgrounds.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Backdrop_ThatIsNotSeen_ChangesNoPixel(bool antialiases)
    {
        using var folder = new TempFolder();
        var plain = FilmExportTests.Pendulum(folder);
        var film = WriteFilm(folder, "f.avi", 3);
        var expected = Draw(plain, 0, 64, 64, antialiases: antialiases);
        foreach (var size in new[] { 20, 0, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            var project = Open(plain.File, s => plain.Document.Settings with { Film = new PmmBackground(film, 0, 0, size, size != 20), Picture = new PmmBackground(film, 0, 0, size, size != 20) });
            var warnings = new List<string>();
            Assert.Equal(expected.Rgba, Draw(project, 0, 64, 64, new NoFilms(), warnings, antialiases).Rgba);
            Assert.Empty(warnings);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>A scene without a background takes the way that it always took: nothing is made and drawn for one, neither a texture nor a shader with its states.</summary>
    [Fact]
    public void NoBackdrop_MakesNothing()
    {
        using var folder = new TempFolder();
        var project = Empty(folder, folder.Write("f.avi", [1]), isShown: false);
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = new NoFilms(), KeepsLog = false };
        renderer.Render(new ProjectPlayer(project) { Size = (64, 64) }.Evaluate(0, true));
        Assert.False(renderer.HasBackdrop);

        // With one it is otherwise.
        using var other = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = new FourColours(), KeepsLog = false };
        other.Render(new ProjectPlayer(Empty(folder, "f.avi")) { Size = (64, 64) }.Evaluate(0, true));
        Assert.True(other.HasBackdrop);
        gpu.CheckDebugLayer();
    }

    /// <summary>Also of a film that only a board shows.</summary>
    [Fact]
    public void FilesOf_HasTheFilmOfTheBoards()
    {
        using var folder = new TempFolder();
        var empty = Empty(folder, folder.Write("f.avi", [1]), isShown: false);
        var project = Open(empty.File, s => empty.Document.Settings with { ScreenCapture = 3 });
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache);
        Assert.Equal([Path.Combine(folder.Path, "f.avi")], renderer.FilesOf(new ProjectPlayer(project).Evaluate(0, true)));
    }

    private sealed class NoFilms : IBackdropFilms
    {
        public FilmPicture At(string file, double seconds) => throw new InvalidOperationException("No film is needed.");

        public void LetGo()
        {
        }
    }

    /// <summary>One picture with 2x2 colours.</summary>
    private sealed class FourColours : IBackdropFilms
    {
        public static readonly byte[] Red = [255, 0, 0], Green = [0, 255, 0], Blue = [0, 0, 255], Yellow = [255, 255, 0];

        public string? Problem { get; init; }

        public Image? Image { get; set; } = new(64, 64, [.. Enumerable.Range(0, 64 * 64).SelectMany(i => (byte[])[.. (i / 64 < 32, i % 64 < 32) switch { (true, true) => Red, (true, false) => Green, (false, true) => Blue, _ => Yellow }, 7])]);

        public int Number { get; set; }

        /// <summary>How often nobody needed it.</summary>
        public int Left { get; private set; }

        public int Asked { get; private set; }

        public FilmPicture At(string file, double seconds)
        {
            Asked++;
            return new(Image, Number, Problem);
        }

        public void LetGo() => Left++;
    }

    /// <summary>Numbers that a file can hold. Below 0 MMD goes on without a limit; ASSUMED: that the picture then is turned round its corner.</summary>
    [Theory]
    [InlineData(0, 0, 20f, 0)]
    [InlineData(1280, 1280, -21f, 3)]
    [InlineData(-1400, 0, 40f, 1)]
    [InlineData(int.MinValue, int.MinValue, 1e30f, 0)]    // The corner is far away, but all that is seen is one point of the picture.
    [InlineData(-1280, -1280, 1e30f, 0)]
    [InlineData(int.MaxValue, int.MaxValue, -1e30f, 0)]
    [InlineData(int.MaxValue, 0, 20f, null)]
    [InlineData(0, 0, 0f, null)]
    [InlineData(0, 0, float.NaN, null)]
    [InlineData(0, 0, float.PositiveInfinity, null)]
    [InlineData(0, 0, float.NegativeInfinity, null)]
    public void Size_CanBeAnything(int x, int y, float size, int? upperLeft)
    {
        using var folder = new TempFolder();
        var film = folder.Write("f.avi", [1]);
        var path = folder.Write("p.pmm", PmmWriter.Write(new Motions.Project { Width = 64, Height = 64 }));
        var image = Draw(Open(path, new PmmBackground(film, x, y, size, true), null), 0, 64, 64, new FourColours());
        byte[][] colours = [FourColours.Red, FourColours.Green, FourColours.Blue, FourColours.Yellow];
        Assert.Equal(upperLeft is { } a ? [.. colours[a], (byte)255] : new byte[] { 255, 255, 255, 0 }, image.Rgba[..4]);
        gpu.CheckDebugLayer();
    }

    /// <summary>Turned by half a circle, as both sides go the other way.</summary>
    [Fact]
    public void Size_BelowZero_TurnsThePicture()
    {
        using var folder = new TempFolder();
        var film = folder.Write("f.avi", [1]);
        var path = folder.Write("p.pmm", PmmWriter.Write(new Motions.Project { Width = 64, Height = 64 }));
        var image = Draw(Open(path, new PmmBackground(film, 1280, 1280, -20, true), null), 0, 64, 64, new FourColours());

        byte[] At(int x, int y) => image.Rgba[(((y * 64) + x) * 4)..][..3];
        Assert.Equal((FourColours.Yellow, FourColours.Blue, FourColours.Green, FourColours.Red), (At(10, 10), At(50, 10), At(10, 50), At(50, 50)), Same);

        static bool Same((byte[], byte[], byte[], byte[]) a, (byte[], byte[], byte[], byte[]) b) =>
            a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2) && a.Item3.SequenceEqual(b.Item3) && a.Item4.SequenceEqual(b.Item4);
    }

    /// <summary>The user hears of it once, and the scene is drawn as without it.</summary>
    [Fact]
    public void Film_Unusable_IsToldOnce()
    {
        using var folder = new TempFolder();
        var project = Empty(folder, folder.Write("f.avi", [1]));
        var player = new ProjectPlayer(project) { Size = (64, 64) };
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = new FourColours { Image = null, Problem = "ZZZZ" } };
        for (var i = 0; i < 3; i++)
        {
            Assert.All(Read(gpu.Gpu, renderer.Render(player.Evaluate(i, true))).Rgba.Chunk(4), p => Assert.Equal([255, 255, 255, 0], p));
        }

        Assert.Equal(["ZZZZ"], renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>Whatever comes in between: another picture, another size of the film, none, and an effect that cannot be used.</summary>
    [Fact]
    public void Film_Changes_AreShown()
    {
        using var folder = new TempFolder();
        var project = Empty(folder, folder.Write("f.avi", [1]));
        var player = new ProjectPlayer(project) { Size = (64, 64) };
        var films = new FourColours();
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films };
        byte[] First() => Read(gpu.Gpu, renderer.Render(player.Evaluate(0, true))).Rgba[..4];
        Assert.Equal([255, 0, 0, 255], First());
        films.Image!.Rgba[1] = 200;
        Assert.Equal([255, 0, 0, 255], First());    // not sent again, as it has the same number
        (films.Image, films.Number) = (new Image(1, 1, [9, 8, 7, 0]), 1);
        Assert.Equal([9, 8, 7, 255], First());
        films.Image = null;
        Assert.Equal([255, 255, 255, 0], First());
        (films.Image, films.Number) = (new Image(2, 1, [1, 2, 3, 0, 1, 2, 3, 0]), 1);
        Assert.Equal([1, 2, 3, 255], First());
        gpu.CheckDebugLayer();
    }

    /// <summary>When no frame needs the film, nothing holds it, and it is sent anew when it comes back, as it can be another one. How large it is, is known also where nothing is seen of it.</summary>
    [Fact]
    public void Film_NotNeeded_IsLetGo()
    {
        using var folder = new TempFolder();
        var film = folder.Write("f.avi", [1]);
        var films = new FourColours();
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films };
        byte[] First(PmmBackground? shown, int capture = 0)
        {
            var project = Empty(folder, null);
            project = Open(project.File, s => s with { Film = shown ?? None, ScreenCapture = capture });
            return Read(gpu.Gpu, renderer.Render(new ProjectPlayer(project) { Size = (64, 64) }.Evaluate(0, true))).Rgba[..4];
        }

        void Fill(byte grey) => Array.Fill(films.Image!.Rgba, grey);

        var seen = new PmmBackground(film, 0, 0, 20, true);
        Assert.Null(renderer.FilmSize);
        Assert.Equal([255, 0, 0, 255], First(seen));
        Assert.Equal((new BackdropSize(64, 64), null, 0), (renderer.FilmSize, renderer.PictureSize, films.Left));
        First(seen with { X = 1 });
        Assert.Equal((new BackdropSize(64, 64), 0), (renderer.FilmSize, films.Left));
        Assert.Equal([255, 255, 255, 0], First(seen with { Size = 0 }));
        Assert.Equal((new BackdropSize(64, 64), 0), (renderer.FilmSize, films.Left));

        First(seen with { IsShown = false }, capture: 3);
        Assert.Equal((new BackdropSize(64, 64), 0), (renderer.FilmSize, films.Left));
        First(seen with { IsShown = false });
        Assert.Equal((null, 1), (renderer.FilmSize, films.Left));
        Assert.Equal([255, 0, 0, 255], First(seen));

        // The same number, and yet another picture.
        Fill(50);
        First(seen with { IsShown = false });
        Assert.Equal([50, 50, 50, 255], First(seen));
        Fill(100);
        renderer.ReloadBackdrops();
        Assert.Equal([100, 100, 100, 255], First(seen));
        Assert.Equal(3, films.Left);
        gpu.CheckDebugLayer();
    }

    /// <summary>A project that was saved with size 0: nothing is seen, but it has to be known how large the file is, so that the mouse can make it larger. A film is read once for that and not for each frame.</summary>
    [Fact]
    public void SizeZero_FromTheBeginning_HasTheSizeOfTheFile()
    {
        using var folder = new TempFolder();
        var (film, picture) = (folder.Write("f.avi", [1]), Path.Combine(folder.Path, "p.png"));
        PngWriter.Save(picture, new Image(8, 4, [.. Enumerable.Repeat((byte)9, 8 * 4 * 4)]));
        var films = new FourColours();
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films, KnowsAllSizes = true };
        var project = Empty(folder, null);
        foreach (var x in new[] { 0, 5 })
        {
            var project2 = Open(project.File, new PmmBackground(film, x, 0, 0, true), new PmmBackground(picture, x, 0, 0, true));
            Assert.All(Read(gpu.Gpu, renderer.Render(new ProjectPlayer(project2) { Size = (64, 64) }.Evaluate(0, true))).Rgba.Chunk(4), p => Assert.Equal([255, 255, 255, 0], p));
            Assert.Equal((new BackdropSize(64, 64), new BackdropSize(8, 4), 0), (renderer.FilmSize, renderer.PictureSize, films.Left));
            Assert.Equal(1, films.Asked);
        }

        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>Larger than any screen and not made smaller, too large for the graphics card, and no picture at all.</summary>
    [Fact]
    public void Picture_OfAnySize()
    {
        using var folder = new TempFolder();
        string Write(string name, int width, int height)
        {
            // Lines of black and white, two pixels wide, as the picture lies half a pixel beside those of the output: made smaller they would be grey.
            var file = Path.Combine(folder.Path, name);
            PngWriter.Save(file, new Image(width, height, [.. Enumerable.Range(0, width * height).SelectMany(i => (byte[])[.. Enumerable.Repeat((byte)(i % width / 2 % 2 * 255), 3), 255])]));
            return file;
        }

        var path = folder.Write("p.pmm", PmmWriter.Write(new Motions.Project { Width = 64, Height = 64 }));
        Image Show(string file, List<string> warnings) => Draw(Open(path, null, new PmmBackground(file, 0, 0, 20, true)), 0, 64, 64, warnings: warnings);
        var none = new List<string>();
        var large = Show(Write("large.png", 5000, 100), none);
        Assert.Empty(none);
        Assert.Contains(large.Rgba.Chunk(4), p => p[0] < 20);
        Assert.Contains(large.Rgba.Chunk(4), p => p[0] > 235);

        foreach (var file in new[] { Write("huge.png", 16385, 1), folder.Write("broken.bmp", [1, 2, 3]) })
        {
            var told = new List<string>();
            Assert.All(Show(file, told).Rgba.Chunk(4), p => Assert.Equal([255, 255, 255, 0], p));
            Assert.Contains(Path.GetFileName(file), Assert.Single(told));
            Assert.Contains("背景", told[0]);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>A film behind the scene costs no buffer for each picture: neither here nor on the graphics card.</summary>
    [Fact]
    public void Film_TakesNoNewMemoryForEachPicture()
    {
        using var folder = new TempFolder();
        var project = Empty(folder, folder.Write("f.avi", [1]));
        var player = new ProjectPlayer(project) { Size = (64, 64) };
        var films = new FourColours { Image = new Image(1920, 1080, new byte[1920 * 1080 * 4]) };
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films, KeepsLog = false };
        for (var i = 0; i < 10; i++)
        {
            Next();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 20; i++)
        {
            Next();
        }

        Assert.InRange((GC.GetAllocatedBytesForCurrentThread() - before) / 20, 0, 8000);
        gpu.CheckDebugLayer();

        void Next()
        {
            films.Number++;
            renderer.Render(player.Evaluate(films.Number, true));
        }
    }
}
