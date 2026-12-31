using System.Numerics;
using System.Text;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Fx;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Scene.Project;
using Size = System.Drawing.Size;

namespace FacetStage.Tests;

/// <summary>Whole films written into files, from the project on. Comparisons with MMD are in FilmRecordingTests.</summary>
[Collection(GpuCollection.Name)]
public sealed class FilmExportTests(GpuFixture gpu, FilmShaders shaders) : IClassFixture<FilmShaders>
{
    internal const int Side = 64;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>Shows ELAPSEDTIME times 9 on the whole screen: red without anything, green with SyncInEditMode; and TIME in blue.</summary>
    private const string Times = FxScene.Vs + FxScene.ScreenVs + """
        float E : ELAPSEDTIME;
        float S : ELAPSEDTIME < bool SyncInEditMode = true; >;
        float T : TIME;
        float4 ps() : COLOR0 { return float4(E * 9, S * 9, T, 1); }
        technique T < string MMDPass = "object_ss"; string Script = "Pass=P;"; > {
          pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); }
        }
        """;

    /// <summary>A weight that hangs from a support which is pushed.</summary>
    internal static Project Pendulum(TempFolder folder, int mode = 1, bool hasSound = false, bool showsAxes = false, float x = 0)
    {
        var file = folder.Write("p.pmd", SmallPmd.WritePendulum());
        var written = new Motions.Project
        {
            Width = Side, Height = Side, Models = { new ProjectModel(ModelInfo.Load(file), file) }, Sound = hasSound ? folder.Write("s.wav", ProjectPlayTests.Silence(1)) : null,
        };
        written.Models[0].Bone(SmallPmd.Support, Key(0, 0), Key(5, 0), Key(10, 3), Key(20, -2), Key(60, 0));
        var project = ProjectFiles.Open(folder.Write("p.pmm", PmmWriter.Write(written)));
        return project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = mode, ShowsAxes = showsAxes } });

        BoneKey Key(int frame, float at) => new(frame, new Vector3(at + x, 0, 0), Quaternion.Identity);
    }

    private static Project WithEffect(TempFolder folder, string effect)
    {
        var project = ProjectFiles.Open(ProjectPlayTests.Write(folder, "a", effect, hasSound: false));
        return project;
    }

    private static FilmPlan Plan(int last, int perSecond = 30, int first = 0, bool hasAlpha = true, bool hasSound = false) => new(first, last, perSecond, Side, Side, hasSound, hasAlpha);

    private FilmResult Run(Project project, FilmPlan plan, string file, FilmExporter? exporter = null, Func<string, IFilmWriter>? open = null, Action<FilmProgress>? progress = null, CancellationTokenSource? cancel = null) =>
        (exporter ?? new FilmExporter { Shaders = shaders.Cache }).Run(gpu.Gpu, project, PlayOptions.Usual, plan, open ?? plan.OpenAvi(project, null), file, progress ?? (_ => { }), cancel?.Token ?? TestContext.Current.CancellationToken);

    private string Write(Project project, FilmPlan plan, TempFolder folder, string name)
    {
        var file = Path.Combine(folder.Path, name);
        var result = Run(project, plan, file);
        Assert.Equal((FilmEnd.Done, plan.Count, file, null), (result.End, result.Pictures, result.File, result.Error));
        return file;
    }

    /// <summary>What lies beside the project's files.</summary>
    private static string[] Films(TempFolder folder) => [.. Directory.GetFiles(folder.Path, "*.avi").Select(f => Path.GetFileName(f)!).Order()];

    [Fact]
    public void Film_Twice_IsTheSame()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder, hasSound: true);
        var plan = FilmPlan.Of(project) with { Last = 40, PerSecond = 60 };
        Assert.Equal((0, Side, Side, true), (plan.First, plan.Width, plan.Height, plan.HasSound));
        var swings = new List<float>();
        var told = new List<FilmProgress>();
        var exporter = new FilmExporter { Drawing = (_, state) => swings.Add(state.Objects[0].BoneWorlds[2].M12) };

        var first = Path.Combine(folder.Path, "1.avi");
        Assert.Equal(FilmEnd.Done, Run(project, plan, first, exporter, progress: told.Add).End);
        var second = Write(project, plan, folder, "2.avi");
        var third = Write(Pendulum(folder, hasSound: true), plan, folder, "3.avi");

        Assert.True(swings.Max() - swings.Min() > 0.1, "It does not swing.");
        Assert.True(File.ReadAllBytes(first).AsSpan().SequenceEqual(File.ReadAllBytes(second)));
        Assert.True(File.ReadAllBytes(first).AsSpan().SequenceEqual(File.ReadAllBytes(third)));
        Assert.Equal(plan.Count, AviSound.Read(first).Pictures);
        Assert.Equal(["1.avi", "2.avi", "3.avi"], Films(folder));
        Assert.Equal((plan.Count, plan.Count), (told[^1].Done, told[^1].Count));
        Assert.Equal(told.Select(t => t.Done).Order(), told.Select(t => t.Done));
        gpu.CheckDebugLayer();
    }

    /// <summary>The same picture as "render" gives, each frame by itself: here nothing depends on the frames before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Film_Picture_IsWhatRenderDraws(bool antialiases)
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder, mode: 0);
        var (plan, file) = (Plan(12), Path.Combine(folder.Path, "a.avi"));
        var options = PlayOptions.Usual with { Antialiases = antialiases };

        Assert.Equal(FilmEnd.Done, new FilmExporter().Run(gpu.Gpu, project, options, plan, plan.OpenAvi(project, null), file, _ => { }, TestContext.Current.CancellationToken).End);

        using var film = new OutputFilm(file);
        foreach (var frame in new[] { 0, 7, 12 })
        {
            using var renderer = new FrameRenderer(gpu.Gpu);
            var expected = gpu.Gpu.ReadBack(renderer.Render(new ProjectPlayer(project) { Options = options }.Evaluate(frame, playing: true)));
            Assert.Equal(Turned(expected), film.Picture(frame).Rgba);
        }

        Assert.NotEqual(film.Picture(0).Rgba, film.Picture(12).Rgba);
        gpu.CheckDebugLayer();

        static byte[] Turned(byte[] bgra)
        {
            for (var i = 0; i < bgra.Length; i += 4)
            {
                (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            }

            return bgra;
        }
    }

    /// <summary>Whatever does not ask for SyncInEditMode has the time between two pictures from the first on; what does has 0 there.</summary>
    [Fact]
    public void Film_60_ElapsedIsOneSixtieth()
    {
        using var folder = new TempFolder();
        using var film = new OutputFilm(Write(WithEffect(folder, Times), Plan(12, 60, first: 3), folder, "t.avi"));

        const int elapsed = 38;    // 9 / 60 of 255
        Assert.Equal(20, film.Count);
        for (var i = 0; i < film.Count; i++)
        {
            // In a corner, where no shadow of the model falls.
            var pixel = film.Picture(i).Rgba.AsSpan(((Side * 7) + 10) * 4, 3).ToArray();
            Assert.Equal((elapsed, i == 0 ? 0 : elapsed), (pixel[0], pixel[1]));
            Assert.Equal((0.1 + (i / 60.0)) * 255, pixel[2], 0.51);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Green comes nearer to 1 with time, as the eye of ray-mmd does with HDR_EYE_ADAPTATION, and red counts the drawings, 1 of 255 for each. Both are kept in a texture of one pixel.
    /// </summary>
    /// <param name="step">What green does in one drawing.</param>
    /// <param name="keeps">Off, nothing is left of the drawing before.</param>
    private static string Adapting(string step, bool keeps = true, string elapsed = "") => FxScene.Vs + FxScene.ScreenVs + $$"""
        float E : ELAPSEDTIME {{elapsed}};
        float4 Black = { 0, 0, 0, 1 };
        texture2D Kept : RENDERCOLORTARGET < int Width = 1; int Height = 1; string Format = "A32B32G32R32F"; >;
        sampler S = sampler_state { texture = <Kept>; MinFilter = POINT; MagFilter = POINT; };
        float4 next() : COLOR0 { float4 old = tex2D(S, 0.5); return float4(old.r + 1 / 255.0, {{step}}, 0, 1); }
        float4 show() : COLOR0 { return tex2D(S, 0.5); }
        technique T < string MMDPass = "object_ss"; string Script = "RenderColorTarget0=Kept; {{(keeps ? "" : "ClearSetColor=Black; Clear=Color; ")}}Pass=A; RenderColorTarget0=; Pass=B;"; > {
          pass A < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 next(); }
          pass B < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 show(); }
        }
        """;

    private const string TowardsOne = "old.g + (1 - old.g) * (1 - exp2(-1.45 * E))";

    /// <summary>Red and green in the first pictures of a film with this effect.</summary>
    private (int Drawings, int Kept)[] Adapt(string effect, int perSecond = 30, FilmExporter? exporter = null)
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "a.avi");
        Assert.Equal(FilmEnd.Done, Run(WithEffect(folder, effect), Plan(3, perSecond), file, exporter).End);
        using var film = new OutputFilm(file);
        gpu.CheckDebugLayer();
        return [.. Enumerable.Range(0, film.Count).Select(i => film.Picture(i).Rgba.AsSpan(((Side * 7) + 10) * 4, 3).ToArray()).Select(pixel => ((int)pixel[0], (int)pixel[1]))];
    }

    /// <summary>
    /// MMD has shown the scene for a while when it begins with a film, so an eye that gets used to the light has done that: b_conf_C and b_conf_D of ray_段階5, which were too bright by 18.8 and 22.1
    /// of 255 after one second. Nobody sees the pictures before, and they are always the same.
    /// </summary>
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public void Film_WhatAdapts_BeginsAdapted(int perSecond)
    {
        var numbers = new List<int>();
        var first = Adapt(Adapting(TowardsOne), perSecond, new FilmExporter { Shaders = shaders.Cache, Drawing = (i, _) => numbers.Add(i) });
        Assert.All(first, picture => Assert.Equal(255, picture.Kept));
        Assert.InRange(first[0].Drawings, 10, 150);
        Assert.Equal(first, Adapt(Adapting(TowardsOne), perSecond));

        // Only the pictures of the film itself count as such.
        Assert.Equal(Enumerable.Range(0, first.Length), numbers);
        Assert.Equal(Enumerable.Range(first[0].Drawings, first.Length), first.Select(picture => picture.Drawings));
    }

    /// <summary>All others are drawn once for each picture, as before: what only keeps something, what only asks for the time, and what asks with SyncInEditMode, for which no time passes while MMD stands.</summary>
    [Theory]
    [InlineData("old.g + 0.25", true, "", 64, 128)]
    [InlineData("E * 9", false, "", 76, 76)]
    [InlineData("old.g + E * 9", true, "< bool SyncInEditMode = true; >", 0, 76)]
    public void Film_WhatDoesNotAdapt_IsDrawnOnce(string step, bool keeps, string elapsed, int first, int second)
    {
        var pictures = Adapt(Adapting(step, keeps, elapsed));
        Assert.Equal((1, first), pictures[0]);
        Assert.Equal((keeps ? 2 : 1, second), pictures[1]);
    }

    /// <summary>With large pictures it can take a minute or more: whoever waits sees that it goes on, and can stop it from there.</summary>
    [Fact]
    public void Film_TellsHowFarItIsAdapted()
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var (project, told) = (WithEffect(folder, Adapting(TowardsOne)), new List<FilmProgress>());
        Assert.Equal(FilmEnd.Done, Run(project, Plan(3), Path.Combine(folder.Path, "a.avi"), progress: told.Add).End);
        var before = told.TakeWhile(t => t.Prepared is not null).ToList();
        Assert.InRange(before.Count, 10, 150);
        Assert.All(before, t => Assert.Equal((0, 4), (t.Done, t.Count)));
        Assert.Equal((0, 100), (before[0].Prepared, before[^1].Prepared));
        Assert.Equal(before.Select(t => t.Prepared).Order(), before.Select(t => t.Prepared));
        Assert.All(told.Skip(before.Count), t => Assert.Null(t.Prepared));
        Assert.Equal(4, told[^1].Done);

        var stopped = Run(project, Plan(3), Path.Combine(folder.Path, "b.avi"), progress: t => { if (t.Prepared > 30) { cancel.Cancel(); } }, cancel: cancel);
        Assert.Equal((FilmEnd.Cancelled, 0, null), Short(stopped));

        told.Clear();
        Assert.Equal(FilmEnd.Done, Run(WithEffect(folder, Adapting("old.g + 0.25")), Plan(3), Path.Combine(folder.Path, "c.avi"), progress: told.Add).End);
        Assert.All(told, t => Assert.Null(t.Prepared));
    }

    [Fact]
    public void Film_CancelledWhileItAdapts_LeavesNothing()
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var project = WithEffect(folder, Adapting(TowardsOne));
        var exporter = new FilmExporter { Shaders = shaders.Cache, Settling = i => { if (i == 5) { cancel.Cancel(); } } };
        Assert.Equal((FilmEnd.Cancelled, 0, null), Short(Run(project, Plan(3), Path.Combine(folder.Path, "a.avi"), exporter, cancel: cancel)));
        Assert.Empty(Films(folder));
    }

    /// <summary>Axes and lines of the floor are drawn where the project shows them, behind the models; never by other pictures of the renderer.</summary>
    [Fact]
    public void Film_HasAxesWhenShown()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder, showsAxes: true, x: -8);
        using var shown = new OutputFilm(Write(project, Plan(0), folder, "1.avi"));
        using var plain = new OutputFilm(Write(project.With(project.Document with { Settings = project.Document.Settings with { ShowsAxes = false } }), Plan(0), folder, "2.avi"));

        var (with, without) = (shown.Picture(0), plain.Picture(0));
        Assert.True(Count(with, (r, g, b) => (r, g, b) == (0, 255, 0)) > 20, "no green line upwards");
        Assert.True(Count(with, (r, g, b) => (r, g, b) == (0, 0, 255)) > 3, "no blue line to the front");
        Assert.True(Count(with, (r, g, b) => r > 200 && g < 100 && b < 100) > 15, "no red line to the right");
        Assert.True(Count(with, (r, g, b) => r is > 150 and < 250 && r == g && g == b) > 200, "no lines on the floor");
        Assert.Equal(0, Count(without, (r, g, b) => (r, g, b) is (0, 255, 0) or (0, 0, 255)));

        // The weight stands before the green line and hides a part of it.
        var weights = Enumerable.Range(0, Side * Side).Where(i => without.Rgba[(i * 4) + 3] == 255).ToList();
        TestContext.Current.TestOutputHelper!.WriteLine(string.Join('\n', Enumerable.Range(0, Side).Select(y => string.Concat(Enumerable.Range(0, Side).Select(x => (without.Rgba[(((y * Side) + x) * 4) + 3], with.Rgba[(((y * Side) + x) * 4) + 3]) switch { (0, 0) => '.', (0, _) => '-', (255, _) => '#', _ => '+' })))));
        Assert.True(weights.Count > 5);
        Assert.All(weights, i => Assert.True(without.Rgba.AsSpan(i * 4, 4).SequenceEqual(with.Rgba.AsSpan(i * 4, 4))));

        var player = new ProjectPlayer(project);
        Assert.False(player.Evaluate(0, playing: true).HasAxes);
        gpu.CheckDebugLayer();

        static int Count(Image image, Func<int, int, int, bool> test) =>
            Enumerable.Range(0, image.Width * image.Height).Count(i => test(image.Rgba[i * 4], image.Rgba[(i * 4) + 1], image.Rgba[(i * 4) + 2]));
    }

    /// <summary>As MMD writes it: 0 where nothing is, but white. Without it everything is opaque and looks the same.</summary>
    [Fact]
    public void Film_Alpha()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder);
        using var with = new OutputFilm(Write(project, Plan(0), folder, "1.avi"));
        using var without = new OutputFilm(Write(project, Plan(0, hasAlpha: false), folder, "2.avi"));

        var (a, b) = (with.Picture(0).Rgba, without.Picture(0).Rgba);
        Assert.Equal([255, 255, 255, 0], a[..4]);
        Assert.Contains(Enumerable.Range(0, Side * Side), i => a[(i * 4) + 3] == 255);
        for (var i = 0; i < a.Length; i += 4)
        {
            Assert.True(a.AsSpan(i, 3).SequenceEqual(b.AsSpan(i, 3)));
            Assert.Equal(255, b[i + 3]);
        }
    }

    [Fact]
    public void Film_Cancelled_IsReadable()
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var old = folder.Write("a.avi", [1, 2, 3]);

        var result = Run(Pendulum(folder, hasSound: true), Plan(300, hasSound: true), old, new FilmExporter { Drawing = (i, _) => { if (i == 40) { cancel.Cancel(); } } }, cancel: cancel);

        Assert.Equal((FilmEnd.Cancelled, null), (result.End, result.Error));
        Assert.InRange(result.Pictures, 30, 41);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(old));
        CheckKept(result, folder);

        // Before there is anything nothing is left.
        File.Delete(result.File!);
        cancel.Cancel();
        Assert.Equal((FilmEnd.Cancelled, 0, null), Short(Run(Pendulum(folder), Plan(300), old, cancel: cancel)));
        Assert.Equal(["a.avi"], Films(folder));
        gpu.CheckDebugLayer();
    }

    /// <summary>The pictures of an AVI without compression are what an MP4 has to show.</summary>
    [Fact]
    public void Mp4_ShowsWhatTheProjectShows()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder, hasSound: true);
        var plan = Plan(45, first: 5, hasAlpha: false, hasSound: true);
        using var exact = new OutputFilm(Write(project, plan, folder, "a.avi"));
        var file = Path.Combine(folder.Path, "a.mp4");
        Assert.Equal((FilmEnd.Done, 41, file), Short(Run(project, plan, file, open: plan.OpenMp4(project, Mp4Quality.Usual))));
        using var film = new Mp4Reader(file);
        var (number, worst) = (0, 0.0);
        foreach (var (time, picture) in film.Pictures())
        {
            Assert.Equal(number / 30.0, time, 0.001);
            var there = exact.Picture(number++).Rgba;
            worst = Math.Max(worst, Enumerable.Range(0, Side * Side).Average(i => (Math.Abs(there[i * 4] - picture[(i * 4) + 2]) + Math.Abs(there[(i * 4) + 1] - picture[(i * 4) + 1]) + Math.Abs(there[(i * 4) + 2] - picture[i * 4])) / 3.0));
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"worst average {worst:F2}");
        Assert.Equal(41, number);
        Assert.InRange(worst, 0, 4);
        Assert.True(film.HasSound);
    }

    /// <summary>Stopped by the user, or because the disk is nearly full: what is written can be read, and the film of before is there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mp4_Stopped_IsReadable(bool isCancelled)
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder, hasSound: true);
        var plan = Plan(100_000, hasAlpha: false, hasSound: true);
        var file = folder.Write("a.mp4", [1, 2]);
        using var cancel = new CancellationTokenSource();
        var result = Run(project, plan, file, new FilmExporter { Shaders = shaders.Cache, FreeSpace = _ => isCancelled ? null : 1 }, plan.OpenMp4(project, Mp4Quality.Usual), progress =>
        {
            if (isCancelled && progress.Done >= 20)
            {
                cancel.Cancel();
            }
        }, cancel);
        Assert.Equal(isCancelled ? FilmEnd.Cancelled : FilmEnd.Failed, result.End);
        Assert.Equal([1, 2], File.ReadAllBytes(file));
        Assert.EndsWith(".mp4", result.File);
        using var film = new Mp4Reader(result.File!);
        Assert.Equal(result.Pictures, film.Pictures().Count());
        Assert.InRange(result.Pictures, 20, 1000);
    }

    /// <summary>Stopped before the first picture, and refused: nothing is left, and the reason is the right one.</summary>
    [Fact]
    public void Mp4_WithoutPictures_LeavesNothing()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder);
        var (plan, file) = (Plan(10, hasAlpha: false), Path.Combine(folder.Path, "a.mp4"));
        using var cancel = new CancellationTokenSource();
        var exporter = new FilmExporter { Shaders = shaders.Cache, Drawing = (_, _) => throw new OperationCanceledException(cancel.Token) };
        cancel.Cancel();
        Assert.Equal((FilmEnd.Cancelled, 0, null), Short(Run(project, plan, file, exporter, plan.OpenMp4(project, Mp4Quality.Usual), cancel: cancel)));

        plan = plan with { Width = 63 };
        var refused = Run(project, plan, file, open: plan.OpenMp4(project, Mp4Quality.Usual));
        Assert.Equal((FilmEnd.Failed, 0, null), Short(refused));
        Assert.Contains("62×64", refused.Error);
        Assert.Empty(Directory.GetFiles(folder.Path, "*.mp4"));
    }

    private static (FilmEnd, int, string?) Short(FilmResult result) => (result.End, result.Pictures, result.File);

    /// <summary>What was written so far is beside the place of the film, and any program can read it.</summary>
    private static void CheckKept(FilmResult result, TempFolder folder)
    {
        Assert.Equal(["a.avi", Path.GetFileName(result.File!)], Films(folder).OrderBy(f => f.Length));
        Assert.Equal(folder.Path, Path.GetDirectoryName(result.File));
        using var film = new OutputFilm(result.File!);
        Assert.Equal(result.Pictures, film.Count);
        Assert.Contains(film.Picture(film.Count - 1).Rgba.Chunk(4), pixel => pixel[3] == 255);
    }

    /// <summary>A file on a disk with room for so many bytes.</summary>
    private sealed class SmallDisk(string path, long room) : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite)
    {
        public override void SetLength(long value)
        {
            if (value > room)
            {
                throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
            }

            base.SetLength(value);
        }
    }

    /// <summary>Windows says so in the middle, or the look at every hundredth picture does before.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Film_DiskFull_KeepsTheOldFile(bool isSeenBefore)
    {
        using var folder = new TempFolder();
        var (project, plan) = (Pendulum(folder), Plan(400));
        var old = folder.Write("a.avi", [1, 2, 3]);
        var asked = 0;
        var exporter = new FilmExporter { FreeSpace = _ => isSeenBefore && ++asked > 1 ? 199_000_000 : 1L << 40 };

        var result = Run(project, plan, old, exporter,
            path => new AviFilm(isSeenBefore ? new FileStream(path, FileMode.CreateNew) : new SmallDisk(path, 1_000_000), Side, Side, 30, plan.Count, null, 0, null));

        Assert.Equal(FilmEnd.Failed, result.End);
        Assert.Contains("空き", result.Error);
        Assert.False(FileProblem.IsEnglish(result.Error!));
        Assert.InRange(result.Pictures, isSeenBefore ? 200 : 40, isSeenBefore ? 200 : 65);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(old));
        CheckKept(result, folder);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Another program holds a part of the file: all of it, so that no picture more can be written, or the beginning, which is written last. What is there then is no film, and is not called one. It is still there,
    /// as nobody has been asked.
    /// </summary>
    [Theory]
    [InlineData("a.avi", true, false)]
    [InlineData("a.avi", false, false)]
    [InlineData("a.mp4", true, false)]
    [InlineData("a.mp4", false, false)]
    [InlineData("a.mp4", false, true)]
    public void Film_NotFinished_IsNotCalledReadable(string name, bool holdsAll, bool isUnexpected)
    {
        using var folder = new TempFolder();
        var (project, plan, file) = (Pendulum(folder), Plan(60, hasAlpha: false), folder.Write(name, [1, 2, 3]));
        FileStream? holder = null;
        var exporter = new FilmExporter
        {
            Drawing = (i, _) =>
            {
                if (i == 30)
                {
                    holder = Hold(folder.Path, holdsAll);
                }

                if (i == 40 && isUnexpected)
                {
                    throw new InvalidOperationException("oops");
                }
            },
        };
        FilmResult Begin() => Run(project, plan, file, exporter, name == "a.mp4" ? plan.OpenMp4(project, Mp4Quality.Usual) : null);
        string part;
        if (isUnexpected)
        {
            var error = Assert.Throws<FilmBrokenException>(Begin);
            Assert.False(error.IsReadable);
            Assert.Contains("再生できません", error.Message);
            Assert.Contains(error.File, error.Message);
            part = error.File;
        }
        else
        {
            var result = Begin();
            Assert.Equal((FilmEnd.Failed, false), (result.End, result.IsReadable));
            Assert.False(FileProblem.IsEnglish(result.Error!));
            part = result.File!;
        }

        Assert.True(File.Exists(part));

        holder!.Dispose();
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        gpu.CheckDebugLayer();
    }

    /// <summary>Keeps others from writing into the film that is not complete.</summary>
    internal static FileStream Hold(string folder, bool all)
    {
        var file = File.Open(Assert.Single(Directory.GetFiles(folder, $"*{Texts.Unfinished}*")), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        // In an .mp4 the size that is written last stands behind the number of the Windows version, at 63 or 64: a program that says it knows Windows 10, as dotnet.exe does, gets the longer number.
        file.Lock(0, all ? long.MaxValue : 256);
        return file;
    }

    /// <summary>A picture that was there goes only when the new one is whole: here another program holds it.</summary>
    [Fact]
    public void Pictures_KeepTheOldOneUntilTheNewOneIsWhole()
    {
        using var folder = new TempFolder();
        var (project, plan) = (Pendulum(folder), Plan(2));
        var old = folder.Write("p_000002.png", [1, 2, 3]);
        folder.Write("p_000001.png", [1, 2, 3]);

        using (File.Open(old, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = Run(project, plan, folder.Path, open: plan.OpenPictures(project));
            Assert.Equal((FilmEnd.Failed, 1), (result.End, result.Pictures));
        }

        Assert.Equal([1, 2, 3], File.ReadAllBytes(old));
        Assert.Equal(Side, ImageLoader.Load(Path.Combine(folder.Path, "p_000001.png")).Width);
        Assert.Equal(2, Directory.GetFiles(folder.Path, "p_*").Length);
        Assert.Equal(FilmEnd.Done, Run(project, plan, folder.Path, open: plan.OpenPictures(project)).End);
        Assert.Equal(3, Directory.GetFiles(folder.Path, "p_*.png").Length);
        gpu.CheckDebugLayer();
    }

    /// <summary>Numbered pictures that are written stay and are whole, whether the user ends it or the disk does.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pictures_ThatAreWritten_Stay(bool isFull)
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var (project, plan, asked) = (Pendulum(folder), Plan(300), 0);
        var exporter = new FilmExporter
        {
            FreeSpace = _ => isFull && ++asked > 0 ? 199_000_000 : 1L << 40,
            Drawing = (i, _) =>
            {
                if (i == 20 && !isFull)
                {
                    cancel.Cancel();
                }
            },
        };

        var result = Run(project, plan, folder.Path, exporter, plan.OpenPictures(project), cancel: cancel);

        Assert.Equal((isFull ? FilmEnd.Failed : FilmEnd.Cancelled, folder.Path), (result.End, result.File));
        Assert.Equal(isFull, result.Error?.Contains("空き") ?? false);
        Assert.InRange(result.Pictures, isFull ? 100 : 10, isFull ? 100 : 21);
        var files = Directory.GetFiles(folder.Path, "p_*").Order().ToList();
        Assert.Equal(Enumerable.Range(1, result.Pictures).Select(i => $"p_{i:D6}.png"), files.Select(Path.GetFileName));
        Assert.All(files, f => Assert.Equal(Side, ImageLoader.Load(f).Width));
        gpu.CheckDebugLayer();
    }

    /// <summary>An error of the program itself: what is written is a whole file, and the error says where. One while the last progress is told changes nothing any more.</summary>
    [Fact]
    public void Film_WithAnUnexpectedError_SaysWhereItIs()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "a.avi");
        var plan = Plan(50);
        var exporter = new FilmExporter { Drawing = (i, _) => FailIf(i == 40) };

        var error = Assert.Throws<FilmBrokenException>(() => Run(Pendulum(folder), plan, file, exporter));

        Assert.Equal("oops", Assert.IsType<InvalidOperationException>(error.InnerException).Message);
        Assert.Contains(error.File, error.Message);
        Assert.Equal([Path.GetFileName(error.File)], Films(folder));
        using (var film = new OutputFilm(error.File))
        {
            Assert.InRange(film.Count, 30, 40);
        }

        File.Delete(error.File);
        Assert.Throws<InvalidOperationException>(() => Run(Pendulum(folder), plan, file, progress: p => FailIf(p.Done == p.Count)));
        Assert.Equal(["a.avi"], Films(folder));
        gpu.CheckDebugLayer();

        static void FailIf(bool isTime)
        {
            if (isTime)
            {
                throw new InvalidOperationException("oops");
            }
        }
    }

    /// <summary>Before anything is drawn it is known whether it will fit.</summary>
    [Fact]
    public void Check_SaysWhatWillGoWrong()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder);
        var (plan, file) = (Plan(299), Path.Combine(folder.Path, "a.avi"));
        var free = 1L << 40;
        var exporter = new FilmExporter { FreeSpace = _ => free };
        Assert.True(exporter.Check(project, plan, file, isCompressed: false) is { Refusal: null, Questions: [], Notes: [] });

        // 300 pictures of 16 KB, and what is always left free.
        free = 204_000_000;
        Assert.Contains("足りない", Assert.Single(exporter.Check(project, plan, file, isCompressed: false).Questions));
        Assert.Contains("少な", Assert.Single(exporter.Check(project, plan, file, isCompressed: true).Notes));
        Assert.Empty(exporter.Check(project, plan, file, isCompressed: true).Questions);
        free = 206_000_000;
        Assert.Empty(exporter.Check(project, plan, file, isCompressed: false).Questions);

        // Numbered pictures ask when one is there; one behind the last does not matter.
        free = 1L << 40;
        folder.Write("p_000301.png", []);
        Assert.Empty(exporter.Check(project, plan, folder.Path, isCompressed: false).Questions);
        folder.Write("p_000300.png", []);
        Assert.Contains("p_000300.png", Assert.Single(exporter.Check(project, plan, folder.Path, isCompressed: false).Questions));

        Assert.NotNull(exporter.Check(project, plan with { PerSecond = 0 }, file, false).Refusal);
        Assert.Contains("フォルダーがありません", exporter.Check(project, plan, Path.Combine(folder.Path, "無い", "a.avi"), false).Refusal);
    }

    /// <summary>All that belongs to the project, in any way of writing its place, also the files that only its effects name.</summary>
    [Fact]
    public void Film_OverProjectFile_IsRefused()
    {
        using var folder = new TempFolder();
        folder.Write("in.fxsub", Encoding.UTF8.GetBytes(Times));
        var project = WithEffect(folder, "#include \"in.fxsub\"\n");
        foreach (var name in new[] { "a.pmm", "A.PMX", "a.fx", "in.fxsub" })
        {
            var file = Path.Combine(folder.Path, ".", name);
            var before = File.ReadAllBytes(file);
            var result = Run(project, Plan(2), file);
            Assert.Equal((FilmEnd.Failed, 0, null), Short(result));
            Assert.Contains("作品が使", result.Error);
            Assert.Equal(before, File.ReadAllBytes(file));
        }

        // A picture of a model can have the name of a numbered one.
        var pendulum = Pendulum(folder);
        var numbered = pendulum.With(pendulum.Document);
        File.Move(Path.Combine(folder.Path, "p.pmd"), Path.Combine(folder.Path, "gone.pmd"));
        Assert.Equal(FilmEnd.Done, Run(numbered, Plan(1), folder.Path, open: Plan(1).OpenPictures(numbered)).End);
        Assert.Equal(["p_000001.png", "p_000002.png"], Directory.GetFiles(folder.Path, "*.png").Select(Path.GetFileName).Order());
        Assert.Empty(Films(folder));
        gpu.CheckDebugLayer();
    }

    /// <summary>The same file by another name: another way to write the place, and a second name on the disk. It is seen also when another program lets nobody open it.</summary>
    [Fact]
    public void Film_OverProjectFile_ByAnotherName_IsRefused()
    {
        using var folder = new TempFolder();
        var project = WithEffect(folder, "");
        var (model, second) = (Path.Combine(folder.Path, "a.pmx"), Path.Combine(folder.Path, "second.avi"));
        Assert.True(CreateHardLinkW(second, model, 0));
        var before = File.ReadAllBytes(model);
        using (File.Open(model, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            foreach (var file in new[] { @"\\?\" + model, second })
            {
                Assert.True(OutputFiles.IsSame(file, model));
                var check = new FilmExporter().Check(project, Plan(2), file, isCompressed: false);
                Assert.Contains("a.pmx", check.Refusal);
            }

            // To look at it takes nothing from others, and what is not there is no other file.
            Assert.False(OutputFiles.IsSame(Path.Combine(folder.Path, "a.pmm"), model));
            Assert.False(OutputFiles.IsSame(Path.Combine(folder.Path, "none"), Path.Combine(folder.Path, "nothing")));
            Assert.True(OutputFiles.IsSame(Path.Combine(folder.Path, "x", "..", "None"), Path.Combine(folder.Path, "none")));
        }

        Assert.Equal((FilmEnd.Failed, 0, null), Short(Run(project, Plan(2), second)));
        Assert.Equal(before, File.ReadAllBytes(model));

        // A numbered picture that the project uses, in the folder by another name.
        var picture = folder.Write("a_000002.png", [1, 2, 3]);
        var uses = project.With(project.Document);
        Assert.NotNull(FilmExporter.UsedBy([picture], @"\\?\" + folder.Path, Plan(2), uses));
        Assert.Null(FilmExporter.UsedBy([picture], @"\\?\" + folder.Path, Plan(0), uses));
        Assert.Null(FilmExporter.UsedBy([picture, "\0", @"C:\?<>", ""], Path.GetTempPath(), Plan(2), uses));
        gpu.CheckDebugLayer();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLinkW(string name, string file, nint security);

    /// <summary>What somebody else puts there while the film is written is his. The film is whole and gets another name, which is told.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void Film_NameIsTakenMeanwhile(bool? replaces)
    {
        using var folder = new TempFolder();
        var (project, plan, file) = (Pendulum(folder), Plan(3), Path.Combine(folder.Path, "a.avi"));
        folder.Write("a (2).avi", [7]);
        var exporter = new FilmExporter
        {
            Shaders = shaders.Cache,
            Drawing = (i, _) =>
            {
                if (i == 2)
                {
                    folder.Write("a.avi", [1, 2, 3]);
                }
            },
        };
        var result = exporter.Run(gpu.Gpu, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), file, _ => { }, TestContext.Current.CancellationToken, replaces);
        if (replaces == true)
        {
            Assert.Equal((FilmEnd.Done, 4, file), Short(result));
            Assert.Equal(["a (2).avi", "a.avi"], Films(folder));
            return;
        }

        var other = Path.Combine(folder.Path, "a (3).avi");
        Assert.Equal((FilmEnd.Failed, 4, other), Short(result));
        Assert.True(result.IsReadable);
        Assert.Contains("a (3).avi", result.Error);
        Assert.Contains("「a.avi」", result.Error);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        Assert.Equal(["a (2).avi", "a (3).avi", "a.avi"], Films(folder));
        using var film = new OutputFilm(other);
        Assert.Equal(4, film.Count);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The device is really taken away, from Windows' software renderer. What was made of the pictures before is there, and nobody goes on with another graphics card. Nothing may be drawn at that moment, as that
    /// renderer crashes then; the pictures before are still on their way back.
    /// </summary>
    [Fact]
    public void Film_GpuLost_KeepsWhatIsThere()
    {
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var folder = new TempFolder();
        using var warp = Gpu.Create(debug: true, warp: true);
        var old = folder.Write("a.avi", [1, 2, 3]);
        var most = 0;
        var exporter = new FilmExporter
        {
            Drawing = (i, _) =>
            {
                most = i;
                if (i == 30)
                {
                    Lose(warp);
                }
            },
        };

        var plan = Plan(100);
        var project = Pendulum(folder);
        var result = exporter.Run(warp, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), old, _ => { }, TestContext.Current.CancellationToken);

        Assert.Equal((FilmEnd.Failed, 30), (result.End, most));
        Assert.Contains("グラフィックボード", result.Error);
        Assert.InRange(result.Pictures, 27, 30);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(old));
        CheckKept(result, folder);
        Assert.Empty(warp.DebugErrors);
    }

    /// <summary>The same in a window: it goes on with the graphics card opened again, at the frame where it was, and can write the film anew.</summary>
    [Fact]
    public async Task Session_GoesOnAfterFilmWithoutGpu()
    {
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var folder = new TempFolder();
        using var warp = Gpu.Create(debug: true, warp: true);
        var project = Pendulum(folder);
        var (screen, screens) = (new Screen(warp), 0);
        using var session = new PlayerSession(warp, own =>
        {
            screens++;
            return screen = new Screen(own);
        }, () => new ProjectPlayTests.Mute());
        var told = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        session.GpuLost += told.Enqueue;
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(() => project).WaitAsync(Patience, TestContext.Current.CancellationToken));
        session.Playback!.Seek(9);
        Assert.True(SpinWait.SpinUntil(() => screen.Last is { Item1: > 8.9 and < 9.1 }, Patience));

        var isLost = false;
        var result = await Export(session, Plan(100), Path.Combine(folder.Path, "1.avi"), p =>
        {
            if (p.Done >= 5 && !isLost)
            {
                isLost = true;
                Lose(session.Gpu);
            }
        });

        Assert.Equal(FilmEnd.Failed, result.End);
        Assert.Contains("グラフィックボード", result.Error);
        Assert.InRange(result.Pictures, 5, 20);
        using (var film = new OutputFilm(result.File!))
        {
            Assert.Equal(result.Pictures, film.Count);
        }

        Assert.True(SpinWait.SpinUntil(() => !told.IsEmpty, Patience));
        Assert.True(SpinWait.SpinUntil(() => screens == 2 && screen.Last is { Item1: > 8.9 and < 9.1 }, Patience));
        Assert.Equal([true], told);
        Assert.NotSame(warp, session.Gpu);
        Assert.Equal(FilmEnd.Done, (await Export(session, Plan(5), Path.Combine(folder.Path, "2.avi"))).End);
        Assert.Null(session.Failure);
        Assert.Empty(session.Gpu.DebugErrors);
        Assert.Empty(warp.DebugErrors);
    }

    /// <summary>On the drawing thread, while nothing is drawn.</summary>
    private static void Lose(Gpu gpu)
    {
        gpu.Flush();
        using var device = gpu.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>();
        device.RemoveDevice();
    }

    [Fact]
    public void Film_WithoutMemory_SaysSo()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder);
        gpu.Gpu.Creating = (width, _) =>
        {
            if (width == Side)
            {
                throw new GpuException("x") { Problem = GpuProblem.OutOfMemory };
            }
        };
        try
        {
            var result = Run(project, Plan(3), Path.Combine(folder.Path, "a.avi"));
            Assert.Equal((FilmEnd.Failed, 0, null), Short(result));
            Assert.Contains("メモリーが足りない", result.Error);
            Assert.Empty(Films(folder));
        }
        finally
        {
            gpu.Gpu.Creating = null;
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>With more pictures the weight is on the whole frames where a film of 30 has it, and between them not halfway, as when it plays.</summary>
    [Fact]
    public void Film_Of60_SwingsAsThatOf30()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder);
        var (usual, twice) = (Worlds(30), Worlds(60));

        // センター, 支え and the weight; what hangs on the weight follows it one picture late, so half as late here.
        const int weight = 2;
        var ways = usual.Index().Select(f => f.Item.Zip(twice[f.Index * 2]).Take(weight + 1).Max(w => Vector3.Distance(w.First.Translation, w.Second.Translation))).ToList();
        Assert.InRange(ways.Max(), 0, 0.01);
        Assert.Contains(Enumerable.Range(0, 20), i => Vector3.Distance((usual[i][weight].Translation + usual[i + 1][weight].Translation) / 2, twice[(i * 2) + 1][weight].Translation) > 0.01f);

        List<Matrix4x4[]> Worlds(int perSecond)
        {
            var worlds = new List<Matrix4x4[]>();
            var exporter = new FilmExporter { Drawing = (_, _) => worlds.Add(project.Models[0].Model.Worlds.ToArray()) };
            Assert.Equal(FilmEnd.Done, Run(project, Plan(30, perSecond), Path.Combine(folder.Path, "h.avi"), exporter).End);
            return worlds;
        }
    }

    /// <summary>Rates that are no part of 60, and one with more: then some pictures have no step of physics.</summary>
    [Theory]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(120)]
    public void Film_OfAnyRate_IsTheSameTwice(int perSecond)
    {
        using var folder = new TempFolder();
        var plan = Plan(25, perSecond, first: 3);

        var first = File.ReadAllBytes(Write(Pendulum(folder), plan, folder, "1.avi"));

        Assert.True(first.AsSpan().SequenceEqual(File.ReadAllBytes(Write(Pendulum(folder), plan, folder, "2.avi"))));
        gpu.CheckDebugLayer();
    }

    /// <summary>Frames so far away that half a one is no number any more: the film ends all the same.</summary>
    [Fact]
    public async Task Film_FarAway_Ends()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder);

        var film = Task.Run(() => Run(project, Plan(8_400_001, 60, first: 8_400_000), Path.Combine(folder.Path, "f.avi")));

        Assert.Equal((FilmEnd.Done, 4), await film.WaitAsync(Patience, TestContext.Current.CancellationToken) is var result ? (result.End, result.Pictures) : default);
    }

    /// <summary>What the film cannot show is told with it.</summary>
    [Fact]
    public void Film_BrokenEffect_IsWarnedOf()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "w.avi");

        var result = Run(WithEffect(folder, "this is no effect"), Plan(1), file);

        Assert.Equal((FilmEnd.Done, 2, file), Short(result));
        Assert.Contains(result.Warnings, w => w.Contains("a.fx"));
    }

    /// <summary>Stands in for a window; the last picture and its frame.</summary>
    private sealed class Screen(Gpu gpu) : IPlayerScreen
    {
        private int _count;

        public volatile Tuple<double, byte[]>? Last;

        public Size? WaitForTurn()
        {
            Thread.Sleep(2);
            return new Size(Side, Side);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            Last = Tuple.Create(state.Time * 30.0, gpu.ReadBack(overlay is null ? renderer.Render(state) : renderer.Render(state, overlay)));
            Interlocked.Increment(ref _count);
        }

        public void Dispose()
        {
        }

        public void WaitForPictures(int count)
        {
            var until = Volatile.Read(ref _count) + count;
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _count) >= until, Patience), "No pictures.");
        }
    }

    private async Task<(PlayerSession Session, Screen Screen)> Open(Project project)
    {
        var screen = new Screen(gpu.Gpu);
        var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute());
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(() => project).WaitAsync(Patience, TestContext.Current.CancellationToken));
        screen.WaitForPictures(3);
        return (session, screen);
    }

    private static Task<FilmResult> Export(PlayerSession session, FilmPlan plan, string file, Action<FilmProgress>? progress = null, CancellationTokenSource? cancel = null) =>
        session.Export(plan, plan.OpenAvi(session.Project!, null), file, progress ?? (_ => { }), cancel?.Token ?? TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

    /// <summary>Whatever the window shows or plays before, the file is the one that a program without a window writes.</summary>
    [Fact]
    public async Task Film_AfterAnyPlaying_IsTheSame()
    {
        using var folder = new TempFolder();
        var plan = Plan(30, first: 4);
        var expected = File.ReadAllBytes(Write(Pendulum(folder), plan, folder, "0.avi"));
        var (session, screen) = await Open(Pendulum(folder));
        using (session)
        {
            session.Playback!.Seek(17);
            screen.WaitForPictures(3);
            Assert.Equal(FilmEnd.Done, (await Export(session, plan, Path.Combine(folder.Path, "1.avi"))).End);

            session.Playback.Play();
            screen.WaitForPictures(12);
            Assert.Equal(FilmEnd.Done, (await Export(session, plan, Path.Combine(folder.Path, "2.avi"))).End);
            Assert.False(session.Playback.IsPlaying);
        }

        foreach (var name in new[] { "1.avi", "2.avi" })
        {
            Assert.True(expected.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(folder.Path, name))), name);
        }
    }

    /// <summary>Neither the marks of whoever edits nor a pose that is not registered.</summary>
    [Fact]
    public async Task Film_NoMarks()
    {
        using var folder = new TempFolder();
        var project = Pendulum(folder);
        var expected = File.ReadAllBytes(Write(Pendulum(folder), Plan(3), folder, "0.avi"));
        var (session, screen) = await Open(project);
        using var _ = session;
        session.Look = new StandingLook(null, null, _ => new OverlayState([new OverlayShape(OverlayKind.Disc, new Vector2(32), default, default, 20, 0, new Vector4(1, 0, 0, 1))]));
        var frame = (int)Math.Round(session.Playback!.Frame);
        session.Use(PoseEdits.SetBone(new NowValues(project.Document).At(frame), 0, 0, new Vector3(3, 0, 0), Quaternion.Identity));
        screen.WaitForPictures(3);
        Assert.Equal(3, session.Pose!.Models[0].Worlds[0].Translation.X, 0.001);
        Assert.True(SpinWait.SpinUntil(() => screen.Last!.Item2.AsSpan(((Side * 32) + 32) * 4, 3) is [0, 0, 255], Patience), "There is no mark.");

        Assert.Equal(FilmEnd.Done, (await Export(session, Plan(3), Path.Combine(folder.Path, "1.avi"))).End);

        Assert.True(expected.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(folder.Path, "1.avi"))));
    }

    /// <summary>Afterwards the window shows what it showed, and plays. A film without an end is given up when the window closes.</summary>
    [Fact]
    public async Task Session_GoesOnAfterFilm()
    {
        using var folder = new TempFolder();
        var (session, screen) = await Open(Pendulum(folder));
        Task<FilmResult> last;
        using (session)
        {
            session.Playback!.Seek(9);
            Assert.True(SpinWait.SpinUntil(() => screen.Last!.Item1 is > 8.9 and < 9.1, Patience));
            screen.WaitForPictures(3);
            var before = screen.Last!;

            var progress = 0;
            Assert.Equal((FilmEnd.Done, 21), (await Export(session, Plan(20), Path.Combine(folder.Path, "1.avi"), p => progress = p.Done)) is var done ? (done.End, done.Pictures) : default);
            Assert.Equal(21, progress);
            screen.WaitForPictures(3);
            Assert.Equal(before.Item1, screen.Last!.Item1);
            Assert.Equal(before.Item2, screen.Last!.Item2);
            Assert.Null(session.Failure);

            // The next one can be wanted in the moment in which the last one is done.
            for (var i = 0; i < 20; i++)
            {
                var next = session.Export(Plan(0), Plan(0).OpenAvi(session.Project!, null), Path.Combine(folder.Path, "5.avi"), _ => { }, TestContext.Current.CancellationToken);
                Assert.True(SpinWait.SpinUntil(() => next.IsCompleted, Patience));
            }

            // Not at 5 itself: it is told how many are written at that moment, and the thread that writes can have done two since.
            using var cancel = new CancellationTokenSource();
            Assert.Equal(FilmEnd.Cancelled, (await Export(session, Plan(9000), Path.Combine(folder.Path, "2.avi"), p => { if (p.Done >= 5) { cancel.Cancel(); } }, cancel)).End);
            session.Playback.Play();
            screen.WaitForPictures(5);
            Assert.True(session.Playback.IsPlaying);
            Assert.Null(session.Failure);

            last = Export(session, Plan(9_000_000), Path.Combine(folder.Path, "3.avi"));
            Thread.Sleep(200);
        }

        Assert.Equal(FilmEnd.Cancelled, (await last).End);
        Assert.Equal(FilmEnd.Cancelled, (await Export(session, Plan(3), Path.Combine(folder.Path, "4.avi"))).End);
        gpu.CheckDebugLayer();
    }
}

/// <summary>The effects of tests are converted into a folder of their own and not into that of the user, where each run would leave some behind.</summary>
public sealed class FilmShaders : IDisposable
{
    private readonly TempFolder _folder = new();

    public FilmShaders() => Cache = new ShaderCache(Path.Combine(_folder.Path, "shaders"));

    internal ShaderCache Cache { get; }

    public void Dispose() => _folder.Dispose();
}

/// <summary>It measures the memory of its own process, so nothing else may run meanwhile.</summary>
[CollectionDefinition(nameof(FilmMemoryTests), DisableParallelization = true)]
public sealed class FilmMemoryCollection : ICollectionFixture<GpuFixture>;

[Collection(nameof(FilmMemoryTests))]
public sealed class FilmMemoryTests(GpuFixture gpu)
{
    /// <summary>
    /// 3000 pictures. The driver takes memory in blocks, and once more when for the first time all pictures of the reader are on their way together: 13 MB at most, measured with 18000 pictures, and nothing after that.
    /// One picture of 16 KB that is not given back each time would be 32 MB here.
    /// </summary>
    [Fact]
    public void Film_MemoryStays()
    {
        using var folder = new TempFolder();
        var seen = new List<(long Managed, long Card, long Shared)>();
        var exporter = new FilmExporter
        {
            Drawing = (i, _) =>
            {
                if (i % 500 == 499)
                {
                    seen.Add((GC.GetTotalMemory(forceFullCollection: true), gpu.Gpu.VideoMemory, gpu.Gpu.SharedMemory));
                }
            },
        };

        var (project, plan) = (FilmExportTests.Pendulum(folder), new FilmPlan(0, 2999, 30, FilmExportTests.Side, FilmExportTests.Side, false, true));

        var result = exporter.Run(gpu.Gpu, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), Path.Combine(folder.Path, "m.avi"), _ => { }, TestContext.Current.CancellationToken);

        Assert.Equal(FilmEnd.Done, result.End);

        TestContext.Current.TestOutputHelper!.WriteLine(string.Join("\n", seen));
        Assert.Equal(6, seen.Count);
        Assert.InRange(seen[^1].Managed - seen[1].Managed, -10_000_000, 2_000_000);
        Assert.InRange(seen[^1].Card - seen[1].Card, -100_000_000, 24_000_000);
        Assert.InRange(seen[^1].Shared - seen[1].Shared, -100_000_000, 24_000_000);
    }
}

/// <summary>With a codec, which only one test at a time may use, and as the program that the user starts.</summary>
[Collection(nameof(VideoCodecTests))]
public sealed class ExportCommandTests
{
    private static string Project(TempFolder folder) => ProjectPlayTests.Write(folder, "a", hasSound: false);

    [Fact]
    public void Export_WritesFilmsAndPictures()
    {
        using var folder = new TempFolder();
        var (project, film, small) = (Project(folder), Path.Combine(folder.Path, "a.avi"), Path.Combine(folder.Path, "b.avi"));

        var (code, text) = ViewerProgram.Run("export", project, "--out", film, "--first", "2", "--last", "4", "--fps", "60", "--mmd", folder.Path);
        Assert.True(code == 0, text);
        Assert.Contains($"書き出しました: {film}（6枚", text);
        using (var read = new OutputFilm(film))
        {
            Assert.Equal((6, 1280, 720, 60), (read.Count, read.Video.Width, read.Video.Height, read.Video.Rate));
        }

        (code, text) = ViewerProgram.Run("export", project, "--out", small, "--last", "0", "--codec", "msvc", "--mmd", folder.Path);
        Assert.True(code == 0, text);
        using (var read = new OutputFilm(small))
        {
            // So the codec "msvc" names what it writes.
            Assert.Equal((1, "CRAM"), (read.Count, AviFormat.Name(read.Video.Compression).ToUpperInvariant()));
            Assert.Equal(1280, read.Picture(0).Width);
        }

        var pictures = Directory.CreateDirectory(Path.Combine(folder.Path, "絵")).FullName;
        (code, text) = ViewerProgram.Run("export", project, "--out", pictures, "--last", "1", "--mmd", folder.Path);
        Assert.True(code == 0, text);
        Assert.Equal(["a_000001.png", "a_000002.png"], Directory.GetFiles(pictures).Select(Path.GetFileName).Order());

        // So is a film, unless that is wanted.
        var before = File.ReadAllBytes(film);
        (code, text) = ViewerProgram.Run("export", project, "--out", film, "--last", "0", "--mmd", folder.Path);
        Assert.Equal(1, code);
        Assert.Contains(film, text);
        Assert.Contains("--overwrite", text);
        Assert.Equal(before, File.ReadAllBytes(film));
        (code, text) = ViewerProgram.Run("export", project, "--overwrite", "--out", film, "--last", "0", "--mmd", folder.Path);
        Assert.True(code == 0, text);
        using (var read = new OutputFilm(film))
        {
            Assert.Equal(1, read.Count);
        }

        (code, text) = ViewerProgram.Run("export", project, "--out", pictures, "--last", "1", "--mmd", folder.Path, "--overwrite");
        Assert.Equal(2, code);
        Assert.Contains("--overwrite は", text);

        // They are there now, so they are not written over.
        (code, text) = ViewerProgram.Run("export", project, "--out", pictures, "--last", "1", "--mmd", folder.Path);
        Assert.Equal(1, code);
        Assert.Contains("a_000001.png", text);
    }

    /// <summary>Whatever the reason says: a full disk names the file in it.</summary>
    [Fact]
    public void Export_Failed_SaysItCannotBePlayed()
    {
        const string file = @"C:\a\x.途中-abc.avi", named = $"「{file}」に書けません。", plain = "容量が足りません。";
        foreach (var reason in new[] { named, plain })
        {
            var broken = ExportCommand.WhyNotWhole(new FilmResult(FilmEnd.Failed, 7, file, reason) { IsReadable = false });
            Assert.StartsWith(reason, broken);
            Assert.EndsWith(Texts.FilmIsUnreadable(file), broken);
            var half = ExportCommand.WhyNotWhole(new FilmResult(FilmEnd.Failed, 7, file, reason) { IsReadable = true });
            Assert.StartsWith(reason, half);
            Assert.Contains("7枚までは", half);
            Assert.Contains(file, half);
        }

        Assert.StartsWith("中止しました。", ExportCommand.WhyNotWhole(new FilmResult(FilmEnd.Cancelled, 7, file, null) { IsReadable = true }));
        Assert.Contains("7枚までは", ExportCommand.WhyNotWhole(new FilmResult(FilmEnd.Cancelled, 7, file, null) { IsReadable = true }));
        Assert.Equal(plain, ExportCommand.WhyNotWhole(new FilmResult(FilmEnd.Failed, 0, null, plain)));
    }

    [Theory]
    [InlineData("a.avi", "--codec", "Zz99", 1, "書き出せませんでした")]
    [InlineData("a.avi", "--codec", "toolong", 2, "--codec")]
    [InlineData("a.avi", "--fps", "241", 2, "--fps")]
    [InlineData("a.avi", "--first", "9001", 2, "--first")]
    [InlineData("a.mov", "--last", "1", 2, "--out")]
    [InlineData("a.mp4", "--codec", "msvc", 2, "--codec")]
    [InlineData("a.mp4", "--quality", "good", 2, "--quality")]
    [InlineData("a.mp4", "--fps", "240", 1, "240")]
    [InlineData("a.avi", "--quality", "best", 2, "--quality")]
    [InlineData(".", "--codec", "msvc", 2, "--codec")]
    [InlineData("a.pmm", "--last", "1", 2, "--out")]
    public void Export_Refuses(string file, string option, string value, int code, string says)
    {
        using var folder = new TempFolder();
        var project = Project(folder);
        var before = File.ReadAllBytes(project);

        var (actual, text) = ViewerProgram.Run("export", project, "--out", Path.Combine(folder.Path, file), option, value, "--mmd", folder.Path);

        Assert.True(code == actual, text);
        Assert.Contains(says, text);
        Assert.Equal(before, File.ReadAllBytes(project));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.avi"));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.mp4"));
    }

    [Fact]
    public void Export_WritesMp4()
    {
        using var folder = new TempFolder();
        var (project, file) = (Project(folder), Path.Combine(folder.Path, "a.MP4"));
        var (code, text) = ViewerProgram.Run("export", project, "--out", file, "--first", "2", "--last", "4", "--fps", "60", "--quality", "high", "--mmd", folder.Path);
        Assert.True(code == 0, text);
        Assert.Contains($"書き出しました: {file}（6枚", text);
        using var film = new Mp4Reader(file);
        Assert.Equal((6, 1280, 720, 60), (film.Pictures().Count(), film.Width, film.Height, film.Rate / film.RateBase));
    }

    /// <summary>A codec that does not take this size says so before anything is drawn, and the file that was there stays.</summary>
    [Fact]
    public void Film_CodecRefuses_NothingIsLeft()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "a.avi");
        Assert.Throws<CodecException>(() => new AviFilm(new FileStream(file, FileMode.CreateNew), 64, 64, 30, 1, null, 0, new CodecChoice(AviFormat.Code("Zz99"), [])));
        File.Delete(file);    // It is closed.
    }

    [Fact]
    public void AviFilm_Compresses()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "a.avi");
        var picture = new byte[64 * 64 * 4];
        picture.AsSpan(0, 64 * 32 * 4).Fill(255);    // the upper half is white
        using (var film = new AviFilm(new FileStream(file, FileMode.CreateNew), 64, 64, 24, 3, null, 0, new CodecChoice(AviFormat.Code("msvc"), [])))
        {
            for (var i = 0; i < 3; i++)
            {
                film.Add(picture);
            }

            film.Finish();
        }

        using var read = new OutputFilm(file);
        Assert.Equal((3, 24), (read.Count, read.Video.Rate));
        Assert.True(new FileInfo(file).Length < picture.Length * 3);
        var image = read.Picture(2);
        Assert.InRange(image.Rgba[0], 240, 255);
        Assert.InRange(image.Rgba[^4], 0, 15);
    }
}
