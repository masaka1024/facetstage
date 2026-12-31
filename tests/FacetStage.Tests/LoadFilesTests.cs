using System.Drawing;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>Models and accessories that come into a project that is shown, and go again: on the thread that draws, with the real renderer.</summary>
[Collection(GpuCollection.Name)]
public sealed class LoadFilesTests(GpuFixture gpu)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    internal sealed class Screen : IPlayerScreen
    {
        private int _count;

        public Action<FrameRenderer, FrameState>? Drawn { get; set; }

        public Action? Waiting { get; set; }

        /// <summary>As a window that is minimised.</summary>
        public volatile bool IsHidden;

        public Size? WaitForTurn()
        {
            Waiting?.Invoke();
            Thread.Sleep(2);
            return IsHidden ? null : new Size(64, 36);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            renderer.Render(state);
            Drawn?.Invoke(renderer, state);
            Interlocked.Increment(ref _count);
        }

        public void Dispose()
        {
        }

        public void WaitForPictures(int count, PlayerSession session)
        {
            var until = Volatile.Read(ref _count) + count;
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _count) >= until || session.Failure is not null, Patience), "No pictures.");
            Assert.Null(session.Failure);
        }
    }

    private async Task<(PlayerSession Session, Screen Screen, string Model)> Open(TempFolder folder, string? effect = null, bool hasSound = false)
    {
        var (screen, file) = (new Screen(), ProjectPlayTests.Write(folder, "a", effect, hasSound));
        var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute());
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(file, folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken));
        return (session, screen, Path.ChangeExtension(file, ".pmx"));
    }

    private static Task<string?> Within(Task<string?> loading) => loading.WaitAsync(Patience, TestContext.Current.CancellationToken);

    private static PmmDocument Moved(PmmDocument document, int model, float x) => PoseEdits.SetBone(document, model, 0, new Vector3(x, 0, 0), Quaternion.Identity);

    /// <summary>The new one is there with the next picture, the others stay what they were, and edits go on; so it is with one that goes.</summary>
    [Fact]
    public async Task Load_AddsAndRemoves_AndKeepsTheOthers()
    {
        using var folder = new TempFolder();
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var small = session.Project!.Document;
        FrameState? last = null;
        screen.Drawn = (_, state) => last = state;
        screen.WaitForPictures(1, session);
        var (kept, pose, playback) = (last!.Objects[0], session.Project.Models[0].Model, session.Playback);

        var two = Moved(ModelEdits.AddModel(small, folder.Write("新しい.pmx", File.ReadAllBytes(file)), ModelLoader.Load(file)), 1, 7);
        Assert.Throws<ArgumentException>(() => session.Use(two));
        Assert.Null(await Within(session.LoadFiles(two, null)));
        screen.WaitForPictures(2, session);
        Assert.Equal(2, last.Objects.Length);
        Assert.Same(kept, last.Objects[0]);
        Assert.Same(pose, session.Project!.Models[0].Model);
        Assert.Same(playback, session.Playback);
        Assert.Equal(new Vector3(7, 0, 0), session.Pose!.Models[1].Worlds[0].Translation);
        Assert.Same(two, session.Pose.Document);

        session.Use(Moved(two, 1, 9));
        screen.WaitForPictures(2, session);
        Assert.Equal(new Vector3(9, 0, 0), session.Pose!.Models[1].Worlds[0].Translation);

        Assert.Null(await Within(session.LoadFiles(ModelEdits.RemoveModel(two, 0), null)));
        screen.WaitForPictures(2, session);
        Assert.Single(last.Objects);
        Assert.Equal(new Vector3(7, 0, 0), session.Pose!.Models[0].Worlds[0].Translation);

        Assert.Null(await Within(session.LoadFiles(small, null)));
        screen.WaitForPictures(2, session);
        Assert.Same(small, session.Pose!.Document);
        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// A project that stands late in a film with one key only: hundreds of pictures are needed for the one behind it. Neither the next project nor the end waits for them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Open_AndEnd_WhileTheBackdropIsRead(bool opensAnother)
    {
        using var folder = new TempFolder();
        var film = BackdropTests.WriteFilm(folder, "f.avi", 1000, isAllKeys: false);
        var (screen, file, next) = (new Screen(), WithFilm(folder, "a", "f.avi"), ProjectPlayTests.Write(folder, "b", null, false));

        using var began = new ManualResetEventSlim();
        var last = 0;
        var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute())
        {
            ReadingBackdrop = i =>
            {
                Volatile.Write(ref last, i);
                if (i >= 20)
                {
                    began.Set();
                    Thread.Sleep(20);
                }
            },
        };
        using var end = session;
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(file, folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken));
        screen.WaitForPictures(1, session);
        session.Playback!.Seek(900);
        Assert.True(began.Wait(Patience, TestContext.Current.CancellationToken));
        if (opensAnother)
        {
            Assert.Equal(new OpeningResult(Opening.Done), await session.Open(next, folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken));
            Assert.Equal("b.pmm", Path.GetFileName(session.Project!.File));
        }
        else
        {
            session.Dispose();
        }

        // To read the other project takes a while.
        Assert.InRange(last, 20, 400);
        File.Delete(film);
        if (opensAnother)
        {
            screen.WaitForPictures(2, session);
        }

        session.Dispose();
        Assert.Null(session.Failure);
        gpu.CheckDebugLayer();
    }

    /// <summary>A project with this film behind it.</summary>
    internal static string WithFilm(TempFolder folder, string name, string film)
    {
        var file = ProjectPlayTests.Write(folder, name, null, false);
        var document = PmmReader.Read(new MemoryStream(File.ReadAllBytes(file)), ModelLoader.Load);
        using var stream = File.Create(file);
        PmmWriter.Write(stream, document with { Settings = document.Settings with { Film = new PmmBackground(film, 0, 0, 20, true) } });
        return file;
    }

    /// <summary>Another project is ready before the film behind this one: whoever wants a picture for a file gets none, not one with the wrong background, and the user is told why.</summary>
    [Fact]
    public async Task Picture_WhenAnotherProjectComes_IsNone()
    {
        using var folder = new TempFolder();
        BackdropTests.WriteFilm(folder, "f.avi", 1000, isAllKeys: false);
        var (screen, file, next) = (new Screen(), WithFilm(folder, "a", "f.avi"), ProjectPlayTests.Write(folder, "b", null, false));
        using var began = new ManualResetEventSlim();
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute())
        {
            ReadingBackdrop = i =>
            {
                if (i >= 20)
                {
                    began.Set();
                    Thread.Sleep(20);
                }
            },
        };
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(file, folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken));
        screen.WaitForPictures(1, session);

        // Between two pictures, so the one for the file is the first that needs the late one of the film.
        var asked = new TaskCompletionSource<Task<PictureTaken?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.Waiting = () =>
        {
            screen.Waiting = null;
            session.Playback!.Seek(900);
            asked.SetResult(session.Picture());
        };
        var picture = await asked.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.True(began.Wait(Patience, TestContext.Current.CancellationToken));
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(next, folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken));

        var taken = await picture.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.Null(taken);
        Assert.Contains("もう一度", Exporting.WhyNoPicture(taken, session.Project));

        // A project that cannot be drawn has gone, and that is said already.
        Assert.Null(Exporting.WhyNoPicture(null, null));
        Assert.Null(Exporting.WhyNoPicture(new PictureTaken(new(1, 1, new byte[4]), []), session.Project));
    }

    /// <summary>What hangs on a model hangs on the one that is there now.</summary>
    [Fact]
    public async Task Load_FindsParentsAnew()
    {
        using var folder = new TempFolder();
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var two = ModelEdits.AddModel(session.Project!.Document, file, ModelLoader.Load(file));
        var hung = ModelEdits.SetParent(Moved(two, 1, 4), 0, -1, new PmmBoneRef(1, 0), null, EditProjects.Usual);
        Assert.Null(await Within(session.LoadFiles(hung, null)));
        screen.WaitForPictures(2, session);
        Assert.Equal(4, session.Pose!.Models[0].Worlds[0].Translation.X);
        Assert.Null(await Within(session.LoadFiles(ModelEdits.RemoveModel(hung, 1), null)));
        screen.WaitForPictures(2, session);
        Assert.Equal(0, session.Pose!.Models[0].Worlds[0].Translation.X);
    }

    /// <summary>Undo of a removal: also when the file has gone meanwhile the model comes back, with a word about it.</summary>
    [Fact]
    public async Task Load_FileGone_ComesBackFromMemory()
    {
        using var folder = new TempFolder();
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var hat = folder.Write("帽子.x", File.ReadAllBytes(PmmFiles.UserFile(@"Accessory\negi.x")));
        var full = ModelEdits.AddAccessory(session.Project!.Document, hat, ModelLoader.Load(hat));
        Assert.Null(await Within(session.LoadFiles(full, null)));
        Assert.Null(await Within(session.LoadFiles(ModelEdits.RemoveAccessory(ModelEdits.RemoveModel(full, 0), 0), null)));
        screen.WaitForPictures(1, session);
        Assert.Empty(session.Project!.Models);
        File.Delete(hat);
        File.Delete(file);
        string[] said = [];
        session.Warned += texts => said = texts;
        Assert.Null(await Within(session.LoadFiles(full, null)));
        screen.WaitForPictures(2, session);
        Assert.Equal((1, 1), (session.Project!.Models.Length, session.Project.Accessories.Length));
        Assert.Same(full, session.Pose!.Document);
        Assert.Contains(said, w => w.Contains("a.pmx") && w.Contains("なくなって"));
        Assert.Contains(said, w => w.Contains("帽子.x") && w.Contains("なくなって"));
    }

    /// <summary>One whose accessory nobody can read: it stays as it was, and the reason is given.</summary>
    [Fact]
    public async Task Load_Broken_KeepsTheProject()
    {
        using var folder = new TempFolder();
        var (session, screen, _) = await Open(folder);
        using var end = session;
        var before = session.Project;
        var error = await Within(session.LoadFiles(ModelEdits.AddAccessory(before!.Document, folder.Write("壊れた.x", "xof 0303txt 0032 Mesh {"u8.ToArray())), null));
        Assert.NotNull(error);
        Assert.Contains("壊れた.x", error);
        screen.WaitForPictures(2, session);
        Assert.Same(before, session.Project);
    }

    /// <summary>All files are fine, but the first picture is not: the project goes on without them, also with edits, and the sound is not held for ever.</summary>
    [Fact]
    public async Task Load_ThatCannotBeDrawn_GoesBack()
    {
        using var folder = new TempFolder();
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var small = session.Project!.Document;
        var isBad = true;
        screen.Drawn = (_, state) =>
        {
            if (isBad && state.Objects.Length == 2)
            {
                throw new IOException("Kaputt.");
            }
        };
        var two = ModelEdits.AddModel(small, file, ModelLoader.Load(file));
        Assert.NotNull(await Within(session.LoadFiles(two, null)));
        screen.WaitForPictures(2, session);
        Assert.Same(small, session.Project!.Document);
        Assert.Throws<ArgumentException>(() => session.Use(two));
        session.Use(Moved(small, 0, 6));
        screen.WaitForPictures(2, session);
        Assert.Equal(6, session.Pose!.Models[0].Worlds[0].Translation.X);
        session.Playback!.Seek(0);
        session.Playback.Play();
        screen.WaitForPictures(20, session);
        Assert.True(session.Playback.Frame > 0);
        session.Playback.Halt();

        isBad = false;
        Assert.Null(await Within(session.LoadFiles(two, null)));
        screen.WaitForPictures(1, session);
        Assert.Equal(2, session.Project!.Models.Length);
        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>The same while nobody can see the window: that it cannot be drawn is found out before the project keeps it, and not with the first picture after that, which would end the whole project.</summary>
    [Fact]
    public async Task Load_ThatCannotBeDrawn_WhileMinimised_GoesBack()
    {
        const string fx = "texture2D Sum : RENDERCOLORTARGET < int Width = 123; int Height = 45; >;" + FxScene.Vs + """
            float4 color() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string MMDPass = "object"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 color(); } }
            """;
        using var folder = new TempFolder();
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var failed = 0;
        session.ProjectFailed += (_, _) => failed++;
        var small = session.Project!.Document;
        var effects = EmmReader.Read(new MemoryStream(FacetStage.Motions.PmmWriter.Bytes(
            $"[Object]\nPmd1 = {small.Models[0].File}\nPmd2 = {file}\n[Effect]\nPmd2 = {folder.Write("a2.fx", System.Text.Encoding.UTF8.GetBytes(fx))}\n")));
        var two = ModelEdits.AddModel(small, file, ModelLoader.Load(file));
        try
        {
            screen.IsHidden = true;
            Assert.True(SpinWait.SpinUntil(() => session.IsResting, Patience));
            gpu.Gpu.Creating = (width, height) =>
            {
                if ((width, height) == (123, 45))
                {
                    throw new GpuException("メモリー不足です。") { Problem = GpuProblem.OutOfMemory };
                }
            };
            var error = await Within(session.LoadFiles(two, effects));
            screen.IsHidden = false;
            SpinWait.SpinUntil(() => failed > 0, 500);
            Assert.Equal(0, failed);
            Assert.Contains("メモリー不足", error);
            screen.WaitForPictures(2, session);
            Assert.Same(small, session.Project!.Document);

            // What can be drawn comes also then.
            gpu.Gpu.Creating = null;
            screen.IsHidden = true;
            Assert.True(SpinWait.SpinUntil(() => session.IsResting, Patience));
            var shown = session.Shown;
            Assert.Null(await Within(session.LoadFiles(two, effects)));
            Assert.Equal((2, shown), (session.Project!.Models.Length, session.Shown));
            screen.IsHidden = false;
            screen.WaitForPictures(2, session);
        }
        finally
        {
            gpu.Gpu.Creating = null;
        }

        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>The newest wins: an edit while the files are read comes with them, and undo before they are there leaves all as it is.</summary>
    [Fact]
    public async Task Load_AndEditsMeanwhile_LastWins()
    {
        using var folder = new TempFolder();
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var small = session.Project!.Document;
        var two = ModelEdits.AddModel(small, file, ModelLoader.Load(file));
        using var goesOn = new ManualResetEventSlim();
        screen.Waiting = () => goesOn.Wait(Patience);
        var loading = session.LoadFiles(two, null);
        session.Use(Moved(two, 1, 3));
        goesOn.Set();
        Assert.Null(await Within(loading));
        screen.WaitForPictures(2, session);
        Assert.Equal(3, session.Pose!.Models[1].Worlds[0].Translation.X);

        goesOn.Reset();
        screen.WaitForPictures(0, session);
        var first = session.LoadFiles(small, null);
        session.Use(two);
        goesOn.Set();
        await Within(first);
        screen.WaitForPictures(3, session);
        Assert.Same(two, session.Project!.Document);

        // Many at once.
        var all = Enumerable.Range(0, 20).Select(i => session.LoadFiles(i % 2 == 0 ? small : two, null)).ToArray();
        Assert.All(await Task.WhenAll(all.Select(Within)), Assert.Null);
        screen.WaitForPictures(3, session);
        Assert.Same(two, session.Project!.Document);

        // Of a project that is gone.
        await session.Open(ProjectPlayTests.Write(folder, "b", hasSound: false), folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.Null(await Within(session.LoadFiles(small, null)));
        Assert.EndsWith("b.pmm", session.Project!.File);
    }

    /// <summary>With .emm and effects: those of the others go on gathering, and one that comes back has its own again.</summary>
    [Fact]
    public async Task Load_BringsTheEffectsOfTheProject()
    {
        const string red = FxScene.Vs + """
            float4 color() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string MMDPass = "object"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 color(); } }
            """;
        using var folder = new TempFolder();
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var fx = folder.Write("赤.fx", System.Text.Encoding.UTF8.GetBytes(red));
        var small = session.Project!.Document;
        var effects = EmmReader.Read(new MemoryStream(FacetStage.Motions.PmmWriter.Bytes($"[Object]\nPmd1 = {small.Models[0].File}\n[Effect]\nPmd1 = {fx}\n")));
        var before = new ProjectContent(small, effects);
        var after = ModelEdits.Do(before, d => ModelEdits.AddModel(d, file, ModelLoader.Load(file)));
        FrameState? last = null;
        screen.Drawn = (_, state) => last = state;
        Assert.Null(await Within(session.LoadFiles(after.Document, after.Effects)));
        screen.WaitForPictures(1, session);
        Assert.Equal([1, 0], last!.Objects.Select(o => o.Effects.Count(e => e.File is not null)));
        var swapped = ModelEdits.Do(after, d => ModelEdits.RemoveModel(d, 0));
        Assert.Null(await Within(session.LoadFiles(swapped.Document, swapped.Effects)));
        screen.WaitForPictures(1, session);
        Assert.Equal([0], last.Objects.Select(o => o.Effects.Count(e => e.File is not null)));
        Assert.Null(await Within(session.LoadFiles(after.Document, after.Effects)));
        screen.WaitForPictures(1, session);
        Assert.Equal([1, 0], last.Objects.Select(o => o.Effects.Count(e => e.File is not null)));
    }

    /// <summary>What was only on the graphics card for one that has gone is given back with the next picture, undo or not: undo uploads it again.</summary>
    [Fact]
    public async Task TwentyAddsAndRemoves_KeepNoMemory()
    {
        using var folder = new TempFolder();
        var (session, screen, _) = await Open(folder);
        using var end = session;
        var small = session.Project!.Document;
        var model = ModelLoader.Load(PmmFiles.UserFile(@"Model\初音ミク.pmd"));
        var textured = folder.Write("絵.png", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "toon01.png")));
        (model.Textures, model.TexturePaths) = (["絵.png"], [textured]);
        model.Materials[0].TextureIndex = 0;
        var full = ModelEdits.AddModel(small, folder.Write("m.pmd", [0]), model);
        (int Textures, int Meshes) count = default;
        screen.Drawn = (renderer, _) => count = (renderer.Textures.Count, renderer.Meshes.Count);
        await Show(small);
        var (empty, used) = (count, 0L);
        await Show(full);
        Assert.True(count.Textures > empty.Textures && count.Meshes == empty.Meshes + 1, $"{empty} {count}");
        for (var i = 0; i < 20; i++)
        {
            await Show(small);
            Assert.Equal(empty, count);
            if (i == 4)
            {
                used = gpu.Gpu.VideoMemory;
            }

            await Show(full);
        }

        await Show(small);
        Assert.Equal(empty, count);
        var grown = (gpu.Gpu.VideoMemory - used) / 1024.0 / 1024;
        TestContext.Current.TestOutputHelper!.WriteLine($"{grown:F1} MB more after 15 further rounds");
        Assert.InRange(grown, -1e6, 8);
        session.Dispose();
        gpu.CheckDebugLayer();

        async Task Show(PmmDocument document)
        {
            Assert.Null(await Within(session.LoadFiles(document, null)));
            screen.WaitForPictures(4, session);
        }
    }

    /// <summary>The model shows the same picture and goes on with its own one. What the effect has loaded goes with the effect.</summary>
    [Fact]
    public async Task Effect_Removed_FreesItsPicture()
    {
        using var folder = new TempFolder();
        var picture = folder.Write("own.png", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "toon01.png")));
        var fx = folder.Write("own.fx", System.Text.Encoding.UTF8.GetBytes(FxScene.Vs + """
            texture Own < string ResourceName = "own.png"; >;
            sampler OwnSampler = sampler_state { texture = <Own>; };
            float4 color() : COLOR0 { return tex2D(OwnSampler, float2(0.5, 0.5)); }
            technique T < string MMDPass = "object"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 color(); } }
            technique S < string MMDPass = "object_ss"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 color(); } }
            """));
        var (session, screen, file) = await Open(folder);
        using var end = session;
        var model = ModelLoader.Load(file);
        (model.Textures, model.TexturePaths) = (["own.png"], [picture]);
        model.Materials[0].TextureIndex = 0;
        var other = folder.Write("b.pmx", File.ReadAllBytes(file));
        var document = ModelEdits.AddModel(session.Project!.Document, other, model);
        var effects = EmmReader.Read(new MemoryStream(FacetStage.Motions.PmmWriter.Bytes($"[Object]\nPmd1 = {document.Models[0].File}\nPmd2 = {other}\n[Effect]\nPmd2 = {fx}\n")));
        var count = 0;
        var warnings = "";
        screen.Drawn = (renderer, _) => (count, warnings) = (renderer.Textures.Count, string.Join('|', renderer.Warnings));

        // Again and again: nothing gathers.
        await Show(null);
        var usual = count;
        for (var i = 0; i < 2; i++)
        {
            await Show(effects);
            Assert.True(count == usual + 1, $"{usual} {count} {warnings}");
            await Show(null);
            Assert.Equal(usual, count);
        }

        session.Dispose();
        gpu.CheckDebugLayer();

        async Task Show(EmmData? now)
        {
            Assert.Null(await Within(session.LoadFiles(document, now)));
            screen.WaitForPictures(4, session);
        }
    }

    /// <summary>Another sound, or none: the film goes on where it is.</summary>
    [Fact]
    public async Task Load_WithoutTheSound_IsSilent()
    {
        using var folder = new TempFolder();
        var (session, screen, _) = await Open(folder, hasSound: true);
        using var end = session;
        var document = session.Project!.Document;
        Assert.NotNull(session.Project.Sound);
        session.Playback!.Play();
        screen.WaitForPictures(3, session);
        Assert.Null(await Within(session.LoadFiles(document with { Settings = document.Settings with { SoundFile = "", PlaysSound = false } }, null)));
        Assert.Null(session.Project!.Sound);
        Assert.True(session.Playback.IsPlaying);
        var frame = session.Playback.Frame;
        screen.WaitForPictures(5, session);
        Assert.True(session.Playback.Frame > frame);
        Assert.Null(await Within(session.LoadFiles(document, null)));
        Assert.NotNull(session.Project!.Sound);
        screen.WaitForPictures(3, session);
        Assert.True(session.Playback.IsPlaying);
    }

    /// <summary>モデル描画順: what is drawn last hides what is drawn before, where nothing is nearer.</summary>
    [Fact]
    public void Order_ChangesThePicture()
    {
        using var folder = new TempFolder();
        var project = ProjectFile.Open(ProjectPlayTests.Write(folder, "a", hasSound: false), folder.Path);
        var file = Path.Combine(folder.Path, "a.pmx");
        var document = project.Document;
        foreach (var color in new[] { new Vector4(1, 0, 0, 0.5f), new Vector4(0, 0, 1, 0.5f) })
        {
            var data = ModelLoader.Load(file);
            foreach (var material in data.Materials)
            {
                (material.Diffuse, material.Ambient) = (color, new Vector3(color.X, color.Y, color.Z));
            }

            document = ModelEdits.AddModel(document, file, data);
        }

        var first = Picture(document = ModelEdits.Show(document, 0, false));
        var other = Picture(ModelEdits.SetDrawOrder(document, [0, 2, 1]));
        Assert.Contains(first.Rgba.Zip(other.Rgba), p => Math.Abs(p.First - p.Second) > 40);
        Assert.Equal(first.Rgba, Picture(ModelEdits.SetCalculationOrder(document, [2, 1, 0])).Rgba);

        Formats.Image Picture(PmmDocument document)
        {
            using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
            var player = new ProjectPlayer(project.For(document, null)) { Size = (128, 72) };
            return gpu.Gpu.ReadImage(renderer.Render(player.Evaluate(0, playing: false, PoseSource.Now)));
        }
    }
}
