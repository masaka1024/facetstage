using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using FacetStage.Compare;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>剛体表示, against the recording "bodies": photos of the window of MMD, whose screen was enlarged to 125%, so that its lines are a little blurred.</summary>
[Collection(GpuCollection.Name)]
public sealed class BodyMarkTests(GpuFixture gpu, FilmShaders shaders) : IClassFixture<FilmShaders>
{
    /// <summary>Where the picture is in the photos.</summary>
    private const int Left = 410, Top = 76, Width = 1303, Height = 734;

    /// <summary>To the right of that MMD has its handles, which are red and green too.</summary>
    private const int Handles = 1080;

    private static OutputRecording Recording => RestRecordings.Get(RestRecipes.Bodies);

    private static ProjectPlayer Player(Project project) => new(project, clock: () => 0) { Options = PlayOptions.Usual with { ShowsBodies = true }, Size = (Width, Height) };

    private static OverlayState Marks(ProjectPlayer player) => new([]) { Bodies = player.Physics.Bodies() };

    /// <summary>What the colours of the lines look like, also where one covers a pixel only in part.</summary>
    /// <param name="share">Of a pixel of white.</param>
    private static bool IsGreen(Image image, int x, int y, float share) => At(image, x, y) is var (r, g, b) && r - b > 155 * share && g - r > 95 * share;

    /// <summary>The blocks of the model are yellow, so on them the other two colours are not alike.</summary>
    /// <param name="ground">How much redder than green the picture is there without lines. The light green floor is 85 below nothing: a faint red line on it is hardly redder than green, though much redder than the floor.</param>
    private static bool IsRed(Image image, int x, int y, float share, int ground = 0) =>
        At(image, x, y) is var (r, g, b) && r - g - ground > (Math.Abs(g - b) < 30 ? 0 : 25) + (255 * share);

    private static (int R, int G, int B) At(Image image, int x, int y)
    {
        var at = ((y * image.Width) + x) * 4;
        return (image.Rgba[at], image.Rgba[at + 1], image.Rgba[at + 2]);
    }

    /// <summary>How many of the pixels of one picture have one of the other beside them, and how many there are.</summary>
    private static (double Share, int Count) Found(Func<int, int, bool> these, Func<int, int, bool> those, int reach)
    {
        var (count, found) = (0, 0);
        for (var y = reach; y < Height - reach; y++)
        {
            for (var x = reach; x < Handles; x++)
            {
                if (!these(x, y))
                {
                    continue;
                }

                count++;
                var isFound = false;
                for (var i = -reach; i <= reach && !isFound; i++)
                {
                    for (var j = -reach; j <= reach && !isFound; j++)
                    {
                        isFound = those(x + i, y + j);
                    }
                }

                found += isFound ? 1 : 0;
            }
        }

        return ((double)found / Math.Max(count, 1), count);
    }

    private Image Draw(ProjectPlayer player, OverlayState? overlay)
    {
        using var films = new BackdropFilms();
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films };
        GpuTexture picture = null!;
        for (var i = 0; i < FrameRenderer.FramesUntilStill; i++)
        {
            var state = player.Evaluate(0, false);
            picture = overlay is null ? renderer.Render(state) : renderer.Render(state, overlay);
        }

        return gpu.Gpu.ReadImage(picture);
    }

    /// <summary>Each line of MMD's is where ours is, and the other way round, in the same of the two colours: from afar, from near, and with a model and a board before them, which hide none.</summary>
    /// <remarks>MMD's are the fainter ones, blurred as they are. Only the red lines before the board are left out, which is as red as they are: they cannot be told from it. All green ones, and the red ones elsewhere, count.</remarks>
    [Theory]
    [InlineData("before.pmm", "窓_剛体.png")]
    [InlineData("before_3.pmm", "窓_剛体_近く.png")]
    [InlineData("before_2.pmm", "窓_剛体_重なり.png")]
    public void Bodies_MatchMmd(string file, string photo)
    {
        var whole = Recording.Picture(photo);
        var mmd = new Image(Width, Height, [.. Enumerable.Range(0, Height).SelectMany(y => whole.Rgba.Skip((((y + Top) * whole.Width) + Left) * 4).Take(Width * 4))]);
        var player = Player(ProjectFiles.Open(Recording.PathOf(file)));
        player.Evaluate(0, false);
        var (ours, plain) = (Draw(player, Marks(player)), Draw(player, null));
        var board = Enumerable.Range(0, Width * Height).Where(i => At(plain, i % Width, i / Width) is (> 245, > 30 and < 60, > 30 and < 60)).ToList();
        Assert.Equal(file == "before_2.pmm", board.Count > 0);
        var (left, right, top, bottom) = board.Count == 0 ? (-1, -1, -1, -1) : (board.Min(i => i % Width) - 3, board.Max(i => i % Width) + 3, board.Min(i => i / Width) - 3, board.Max(i => i / Width) + 3);
        foreach (var isGreen in new[] { true, false })
        {
            var (there, count) = Found((x, y) => IsLine(mmd, x, y, 0.35f), (x, y) => IsLine(ours, x, y, 0.35f), 2);
            var (back, own) = Found((x, y) => IsLine(ours, x, y, 0.35f), (x, y) => IsLine(mmd, x, y, 0.12f), 2);
            TestContext.Current.TestOutputHelper!.WriteLine($"{photo} {(isGreen ? "green" : "red")}: of {count} pixels of MMD's lines ours has {there:P2}, of {own} of ours MMD has {back:P2}");
            Assert.True(count > 2000 && own > 1000, $"{count} {own}");
            Assert.True(there > 0.985, $"{there}");
            Assert.True(back > 0.985, $"{back}");

            // What the picture has there without any line is none: the orange boxes would pass for faint red ones.
            bool IsLine(Image image, int x, int y, float share) =>
                (isGreen ? IsGreen(image, x, y, share) : IsRed(image, x, y, share, Ground(x, y)) && !(x >= left && x <= right && y >= top && y <= bottom)) && !IsAlike(At(image, x, y), At(plain, x, y));
        }

        // Only of what is green, as the floor is. The blurred edge of something blue is less blue than ours, but no line.
        int Ground(int x, int y) => At(plain, x, y) is var (r, g, b) && g > r && g > b ? r - g : 0;

        static bool IsAlike((int R, int G, int B) a, (int R, int G, int B) b) => Math.Abs(a.R - b.R) <= 20 && Math.Abs(a.G - b.G) <= 20 && Math.Abs(a.B - b.B) <= 20;

        gpu.CheckDebugLayer();
    }

    /// <summary>The numbers of the file, for all bodies of the model, green or red by their kind; and where physics moves them, on the bones that they move.</summary>
    [Fact]
    public void Bodies_StandWhereTheyAreCalculated()
    {
        // Without physics, and no bone is moved. For one that is, see below.
        var project = ProjectFiles.Open(Recording.PathOf("before.pmm"));
        var player = Player(project);
        player.Evaluate(0, false);
        var data = project.Models[0].Model.Data;
        var marks = player.Physics.Bodies();
        Assert.Equal(Enumerable.Range(0, data.RigidBodies.Length), marks.Select(m => m.Body));
        Assert.All(marks, m =>
        {
            var body = data.RigidBodies[m.Body];
            Assert.Equal((0, body.Shape, body.Size, body.Mode != 0), (m.Model, m.Shape, m.Size, m.IsMoved));
            Assert.True(Vector3.Distance(body.Position, m.World.Translation) < 0.001f, body.Name);
        });
        Assert.Contains(marks, m => m.IsMoved);

        // Swinging, on each picture, also between two frames: the bone of the body is shown where the body is.
        project = ProjectFiles.Open(RestRecordings.Get(RestRecipes.Rate60).PathOf("before.pmm"));
        player = Player(project);
        var most = 0f;
        var far = 0f;
        foreach (var frame in Enumerable.Range(0, 240).Select(i => i * 0.5))
        {
            player.Evaluate(frame, true);
            foreach (var mark in player.Physics.Bodies())
            {
                var model = project.Models[mark.Model].Model;
                var body = model.Data.RigidBodies[mark.Body];
                var place = Vector3.Transform(body.Position - model.Data.Bones[body.Bone].Position, model.Worlds[body.Bone]);
                most = Math.Max(most, Vector3.Distance(place, mark.World.Translation));
                far = Math.Max(far, Vector3.Distance(body.Position, mark.World.Translation));
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"apart {most}, moved by {far}");
        Assert.True(most < 0.05f, $"{most}");
        Assert.True(far > 1, $"{far}");
    }

    /// <summary>
    /// The pendulum of the recording is moved by a key, and physics is off: MMD shows its bodies where the file has them, and not where the model is (<see cref="MmdAssumptions.BodiesStayWithoutPhysics"/>). Also when physics
    /// had moved them before, of which there is no recording.
    /// </summary>
    [Fact]
    public void Bodies_WithoutPhysics_StayWhereTheFileHasThem()
    {
        var project = ProjectFiles.Open(Recording.PathOf("before_2.pmm"));
        var player = Player(project);
        player.Evaluate(0, false);
        AreInTheFile();
        var model = project.Models[2].Model;
        Assert.True(Vector3.Distance(model.Worlds[model.IndexOf(SmallPmd.Support)].Translation, model.Data.Bones[model.IndexOf(SmallPmd.Support)].Position) > 16);

        player.Use(project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = (int)PhysicsMode.Always } }));
        player.Evaluate(0, false);
        Assert.Contains(player.Physics.Bodies(), m => m.Model == 2 && Vector3.Distance(m.World.Translation, model.Data.RigidBodies[m.Body].Position) > 16);
        player.Use(project);
        player.Evaluate(0, false);
        AreInTheFile();

        void AreInTheFile()
        {
            var marks = player.Physics.Bodies();
            Assert.Contains(marks, m => m.Model == 2);
            Assert.All(marks, m => Assert.Equal(project.Models[m.Model].Model.Data.RigidBodies[m.Body].Position, m.World.Translation, (a, b) => Vector3.Distance(a, b) < 0.001f));
        }
    }

    /// <summary>A model that is not shown has no lines, as nobody would know whose they are. ASSUMED: that MMD does so too.</summary>
    [Fact]
    public void Bodies_OfHiddenModels_AreNotShown()
    {
        var project = ProjectFiles.Open(Recording.PathOf("before_2.pmm"));
        var player = Player(project);
        player.Evaluate(0, false);
        Assert.Equal(project.Models.Where(m => m.Model.Data.RigidBodies.Length > 0).Select(m => m.Index), player.Physics.Bodies().Select(m => m.Model).Distinct().Select(m => project.Models[m].Index));
        project.Models[0].Model.Visible = false;
        Assert.DoesNotContain(player.Physics.Bodies(), m => m.Model == 0);
    }

    /// <summary>The window has them, while it stands and while it plays; the file of a picture and a film have not, and no effect sees them: all are to the bit as without.</summary>
    [Fact]
    public async Task Bodies_NotInFilmsOrPictures()
    {
        using var folder = new TempFolder();
        await using var stand = await LookTests.Stand.Open(gpu.Gpu, () => ProjectFiles.Open(Recording.PathOf("before.pmm")));
        (stand.Screen.Keeps, stand.Screen.Size) = (gpu.Gpu, new(480, 270));
        var plan = new FilmPlan(0, 4, 30, 480, 270, false, true);
        stand.HasToDraw("begin", stand.Session.DrawAgain);
        var plain = stand.Screen.Last!;
        var (picture, film) = ((await stand.Within(stand.Session.Picture()))!.Image.Rgba, await Write("plain.avi"));
        Assert.False(HasLines(plain));

        // Also when the project stands still and is not drawn any more. Another project does not take them away.
        stand.HasToDraw("on", () => stand.Session.Options = PlayOptions.Usual with { ShowsBodies = true });
        Assert.True(HasLines(stand.Screen.Last!));
        Assert.Equal(picture, (await stand.Within(stand.Session.Picture()))!.Image.Rgba);
        Assert.Equal(film, await Write("lines.avi"));
        stand.HasToDraw("other", () => _ = stand.Session.Open(() => ProjectFiles.Open(Recording.PathOf("before_3.pmm"))));
        Assert.True(HasLines(stand.Screen.Last!));

        stand.Session.Playback!.Play();
        stand.WaitForTurns(20);
        Assert.True(HasLines(stand.Screen.Last!));
        stand.Session.Playback.Stop();
        stand.HasToDraw("off", () => stand.Session.Options = PlayOptions.Usual);
        Assert.False(HasLines(stand.Screen.Last!));

        // What effects read is taken before the lines are drawn.
        var player = Player(ProjectFiles.Open(Recording.PathOf("before.pmm")));
        player.Evaluate(0, false);
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache);
        var state = player.Evaluate(0, false);
        var drawn = renderer.Render(state);
        var before = gpu.Gpu.ReadBack(drawn);
        Assert.NotEqual(before, gpu.Gpu.ReadBack(renderer.Render(state, Marks(player))));
        Assert.Equal(before, gpu.Gpu.ReadBack(renderer.Render(state)));
        gpu.CheckDebugLayer();

        async Task<byte[]> Write(string name)
        {
            var file = Path.Combine(folder.Path, name);
            var result = await stand.Within(stand.Session.Export(plan, plan.OpenAvi(stand.Session.Project!, null), file, _ => { }, TestContext.Current.CancellationToken));
            Assert.Equal((FilmEnd.Done, 5), (result.End, result.Pictures));
            return File.ReadAllBytes(file);
        }

        // Blue, green, red.
        static bool HasLines(byte[] pixels) => Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[(i * 4) + 2] > 200 && pixels[(i * 4) + 1] < 90 && pixels[i * 4] < 90) > 100;
    }

    /// <summary>What lies behind the eye, or is no number, is no line across the picture.</summary>
    [Fact]
    public void Lines_AreCutBehindTheEye()
    {
        var player = Player(ProjectFiles.Open(Recording.PathOf("before.pmm")));
        var state = player.Evaluate(0, false);
        var eye = Matrix4x4.Invert(state.Camera.View, out var back) ? back : default;
        var plain = Draw(player, null);
        BodyMark At(Vector3 place, float size = 1) => new(0, 0, 1, new Vector3(size), Matrix4x4.CreateTranslation(place) * eye, true);

        Assert.Equal(plain.Rgba, Draw(player, new OverlayState([]) { Bodies = [At(new(0, 0, -20)), At(new(0, 0, float.NaN)), At(default) with { Size = new(float.NaN) }] }).Rgba);

        // A box around the eye: lines only where its far side is seen.
        Assert.NotEqual(plain.Rgba, Draw(player, new OverlayState([]) { Bodies = [At(default, 10) with { Size = new(4, 4, 30) }] }).Rgba);
        gpu.CheckDebugLayer();
    }

    /// <summary>The command: off when the program starts, for all projects then, and not in the settings, in the project or on the whole screen.</summary>
    [Fact]
    public void Command_SwitchesThem()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "settings.json");
        var project = Recording.PathOf("before.pmm");
        using (var window = new PlayerWindow(gpu.Gpu, file, null, PmmFiles.Recording))
        {
            window.Open(project);
            Assert.False(IsOn(window));
            Assert.False(HasLines(window));
            var document = window.Get(form => form.Editor.Edit!.Document);
            window.Run(Command.ShowBodies);
            Assert.True(IsOn(window));
            Assert.True(HasLines(window));
            Assert.Same(document, window.Get(form => form.Editor.Edit!.Document));
            window.Open(Recording.PathOf("before_3.pmm"));
            Assert.True(IsOn(window) && HasLines(window));

            // Also while it plays, but never on the whole screen.
            window.Do(form => form.Session.Playback!.Play());
            Assert.True(HasLines(window));
            window.Run(Command.FullScreen);
            window.WaitUntil(form => form.Home.Full.IsOn);
            window.WaitForPictures(3);
            Assert.False(HasLines(window));
            window.Do(form => form.Session.Playback!.Stop());
            window.WaitForPictures(3);
            Assert.False(HasLines(window));
            window.Run(Command.FullScreen);
            window.WaitUntil(form => !form.Home.Full.IsOn);
            window.WaitForPictures(3);
            Assert.True(HasLines(window));
            window.Run(Command.ShowBodies);
            Assert.False(IsOn(window) || HasLines(window));
            window.Run(Command.ShowBodies);
        }

        using (var window = new PlayerWindow(gpu.Gpu, file, null, PmmFiles.Recording))
        {
            Assert.False(IsOn(window));
        }

        Assert.DoesNotContain("odies", File.ReadAllText(file));

        static bool IsOn(PlayerWindow window) => window.Get(form =>
        {
            form.Menu.Show(form.Editor.Edit);
            return form.Menu.ItemOf(Command.ShowBodies) is { Enabled: true } item ? item.Checked : throw new InvalidOperationException("Grey.");
        });

        static bool HasLines(PlayerWindow window)
        {
            window.WaitForPictures(3);
            var picture = window.Picture();
            var count = 0;
            for (var y = 0; y < picture.Height; y++)
            {
                for (var x = 0; x < picture.Width * 4 / 5; x++)
                {
                    count += At(picture, x, y) is (> 200, < 90, < 90) or (> 120 and < 190, > 220, < 100) ? 1 : 0;
                }
            }

            return count > 100;
        }
    }
}
