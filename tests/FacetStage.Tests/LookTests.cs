using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using FacetStage.Compare;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>ワイヤーフレーム, ミップマップ and 省エネモード: how a picture is drawn, and when. Against the recording "look".</summary>
[Collection(GpuCollection.Name)]
public sealed class LookTests(GpuFixture gpu, FilmShaders shaders) : IClassFixture<FilmShaders>
{
    private const string Lines = "wire_on.png";

    /// <summary>As recorded, not only what is drawn but also what is not: the outlines, and no lines in the shadow on the ground. One thing at a time is switched off.</summary>
    [Theory]
    [InlineData(Lines)]
    [InlineData("wire_no_ground.png")]
    [InlineData("wire_no_self.png")]
    public void Wireframe_MatchesMmd(string file)
    {
        var (expected, actual) = Wires(file);
        BackdropTests.Check(file, expected, actual);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// NOT within the limits of all other pictures, and no proof that the picture is right: without a background only the pixels of the lines count, and there the mean is 4.61 (limit 2) and the opacity differs by 1.25
    /// (limit 1). This only watches that it gets no worse. The recording is from MMD with Vulkan: its lines were drawn by DXVK with the driver of AMD, which has no exactly rectangular lines (rectangularLines : 0). In it
    /// some nearly level lines have only one row of pixels, with 5 to 7 of 8 samples, and lack the rest in the row beside; a line of one pixel has all 8, and so do ours.
    /// </summary>
    [Fact]
    public void Wireframe_WithoutBackground_MissesTheLimits_ButGetsNoWorse()
    {
        var (expected, actual) = Wires("wire_no_back.png");
        var pixels = Enumerable.Range(0, expected.Width * expected.Height);
        var result = ImageCompare.Compare(expected, actual, [.. pixels.Select(p => Opacity(expected, p) > 0 || Opacity(actual, p) > 0)]);
        var opacity = pixels.Average(p => (double)Math.Abs(Opacity(expected, p) - Opacity(actual, p)));
        var whole = ImageCompare.Compare(expected, actual, [.. pixels.Select(p => Opacity(expected, p) == 255 && Opacity(actual, p) == 255)]);
        TestContext.Current.TestOutputHelper!.WriteLine($"{result}, opacity {opacity:F3}. Where both are opaque: mean {whole.MaskedMean:F3} of {whole.MaskPixels}");
        Assert.True(result is { MaskedMean: <= 4.7, WorstBlock: <= 9 } && opacity <= 1.3, $"Worse than it was: {result}, opacity {opacity:F3}");
        Assert.Equal(0, Astray(expected, actual));
        Assert.Equal(0, Astray(actual, expected));
        gpu.CheckDebugLayer();

        static int Opacity(Image image, int pixel) => image.Rgba[(pixel * 4) + 3];

        // How many pixels of one have nothing of the other beside them.
        static int Astray(Image one, Image other) => Enumerable.Range(0, one.Width * one.Height).Count(p => Opacity(one, p) > 0 && !Enumerable.Range(0, 9).Any(n =>
            (p % one.Width) + (n % 3) - 1 is var x && (p / one.Width) + (n / 3) - 1 is var y && x >= 0 && x < one.Width && y >= 0 && y < one.Height && Opacity(other, (y * one.Width) + x) > 0));
    }

    /// <summary>Without lines of one pixel there are still lines, only wider, and whoever switches them on is told.</summary>
    [Fact]
    public void Wireframe_WithoutNarrowLines_IsDrawn_AndTold()
    {
        using var warp = Gpu.Create(debug: gpu.Gpu.DebugActive, warp: true);
        warp.Pipelines.HasNarrowLines = false;
        using var folder = new TempFolder();
        using var window = new PlayerWindow(warp, Path.Combine(folder.Path, "settings.json"), null, folder.Path);
        window.Open(ProjectPlayTests.Write(folder, "a"));
        window.WaitForPictures(2);
        var filled = window.Picture().Rgba;
        window.Run(Command.Wireframe);
        window.WaitForPictures(2);
        Assert.Equal(Texts.LinesAreWide, window.Get(form => form.Notice.Message));
        Assert.False(filled.AsSpan().SequenceEqual(window.Picture().Rgba));
        window.Run(Command.Wireframe);
        Assert.Equal("", window.Get(form => form.Notice.Message));
        warp.Pipelines.HasNarrowLines = true;
        window.Run(Command.Wireframe);
        Assert.Equal("", window.Get(form => form.Notice.Message));
        Assert.Null(window.Session.Failure);
    }

    private (Image Expected, Image Actual) Wires(string file)
    {
        Assert.SkipUnless(gpu.Gpu.Pipelines.HasNarrowLines, "このWindowsかグラフィックボードでは、線の太さをMMDに合わせられません。");
        var recording = RestRecordings.Get("look");
        var project = BackdropTests.Open(recording.PathOf("before.pmm"), settings => file switch
        {
            "wire_no_ground.png" => settings with { ShowsGroundShadow = false },
            "wire_no_self.png" => settings with { ShowsSelfShadow = false },
            "wire_no_back.png" => settings with { Picture = settings.Picture with { IsShown = false } },
            _ => settings,
        });
        return (recording.Picture(file), Draw(project, PlayOptions.Usual with { IsWireframe = true }));
    }

    /// <summary>The opposite is what the limits have to tell apart: filled faces, and lines with outlines, are both far outside of them.</summary>
    [Fact]
    public void Wireframe_Off_IsAnotherPicture()
    {
        var recording = RestRecordings.Get("look");
        var project = ProjectFiles.Open(recording.PathOf("before.pmm"));
        BackdropTests.Check("wire_off.png", recording.Picture("wire_off.png"), Draw(project, PlayOptions.Usual));
        Assert.ThrowsAny<Exception>(() => BackdropTests.Check(Lines, recording.Picture(Lines), Draw(project, PlayOptions.Usual)));
    }

    /// <summary>
    /// The rectangle of an effect for the screen is filled whatever is switched, and so is what an effect of an object draws on the whole screen. What such an effect draws of the object has lines, unless it
    /// says itself that it is filled.
    /// </summary>
    [Fact]
    public void Wireframe_LeavesPostEffects()
    {
        const string post = FxScene.PostHeader + FxScene.ScreenVs + """
            texture Color : RENDERCOLORTARGET; sampler S = sampler_state { texture = <Color>; };
            float4 ps(float2 t : TEXCOORD0) : COLOR0 { return float4(0, 1, tex2D(S, t).b, 1); }
            technique T < string Script = "RenderColorTarget0=Color; Clear=Color; Clear=Depth; ScriptExternal=Color; RenderColorTarget0=; Pass=P;"; >
            { pass P < string Script = "Draw=Buffer;"; > { VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); } }
            """;
        const string own = FxScene.Vs + """
            float4 red() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string MMDPass = "object"; string Script = "Pass=Whole;"; >
            { pass Whole < string Script = "Draw=Buffer;"; > { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 red(); } }
            """;
        const string filled = FxScene.Vs + """
            float4 red() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string MMDPass = "object"; > { pass P { FILLMODE = SOLID; VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 red(); } }
            """;

        // The edge from one corner to the other is at none of these places.
        float[] places = [0.2f, 0.35f, 0.7f, 0.9f];
        foreach (var antialias in new[] { false, true })
        {
            Assert.Equal(["0 255 0", "0 255 0", "0 255 0", "0 255 0"], Draw(antialias, scene => scene.Add("post.x", post)));
            Assert.Equal(["255 0 0", "255 0 0", "255 0 0", "255 0 0"], Draw(antialias, scene => scene.Add("own.pmx", own)));
            Assert.Equal(["255 0 0", "255 0 0", "255 0 0", "255 0 0"], Draw(antialias, scene => scene.Add("filled.pmx", filled)));
            Assert.Equal(["0 0 0", "0 0 0", "0 0 0", "0 0 0"], Draw(antialias, scene => scene.Add("lines.pmx", FxScene.Solid("1, 0, 0, 1"))));
            Assert.Equal(["0 0 0", "0 0 0", "0 0 0", "0 0 0"], Draw(antialias, scene => scene.Add("plain.x")));

            // They are there, though: some pixel of each has their colour.
            Assert.True(HasLines(antialias, scene => scene.Add("lines.pmx", FxScene.Solid("1, 0, 0, 1")), channel: 2));
            Assert.True(HasLines(antialias, scene => scene.Add("plain.x").Materials[0] = new MaterialState { Diffuse = Vector4.One, Ambient = Vector3.One }, channel: 0));
        }

        gpu.CheckDebugLayer();

        string[] Draw(bool antialias, Action<FxScene> fill)
        {
            using var scene = new FxScene(gpu, 64, 64) { IsWireframe = true, Antialias = antialias };
            fill(scene);
            return scene.Render(places);
        }

        // Blue, green and red.
        bool HasLines(bool antialias, Action<FxScene> fill, int channel)
        {
            using var scene = new FxScene(gpu, 64, 64) { IsWireframe = true, Antialias = antialias };
            fill(scene);
            var pixels = gpu.Gpu.ReadBack(scene.Renderer.Render(scene.Frame()));
            return Enumerable.Range(0, 64 * 64).Any(p => pixels[(p * 4) + channel] > 100);
        }
    }

    [Theory]
    [InlineData("mip_off.png", false)]
    [InlineData("mip_on.png", true)]
    public void Mipmaps_Off_MatchesMmd(string file, bool hasMipmaps)
    {
        var recording = RestRecordings.Get("look");
        BackdropTests.Check(file, recording.Picture(file), Draw(ProjectFiles.Open(recording.PathOf("before_2.pmm")), PlayOptions.Usual with { HasMipmaps = hasMipmaps }));
        gpu.CheckDebugLayer();
    }

    /// <summary>MME_MIPMAP is not there at all, not 0; and it takes effect with the next picture, in both directions, although the file is the same.</summary>
    [Fact]
    public void Mipmaps_Off_HasNoMacro()
    {
        const string effect = FxScene.Vs + """
            #ifdef MME_MIPMAP
            float4 ps() : COLOR0 { return float4(1, 0, 0, 1); }
            #else
            float4 ps() : COLOR0 { return float4(0, 1, 0, 1); }
            #endif
            technique T { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            """;
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", effect);
        Assert.Equal(["255 0 0"], scene.Render());
        scene.HasMipmaps = false;
        Assert.Equal(["0 255 0"], scene.Render());
        scene.HasMipmaps = true;
        Assert.Equal(["255 0 0"], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
    }

    /// <summary>An effect that cannot do without the macro is not drawn as it was before: a film, which knows nothing of that, could not show the same.</summary>
    [Fact]
    public void Mipmaps_Off_ThatCannotBeConverted_IsDrawnTheStandardWay()
    {
        var effect = "#ifndef MME_MIPMAP\n#error mipmaps\n#endif\n" + FxScene.Solid("1, 0, 0, 1");
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", effect);
        Assert.Equal(["255 0 0"], scene.Render());
        scene.HasMipmaps = false;
        var alone = scene.Render();
        Assert.NotEqual(["255 0 0"], alone);
        Assert.Single(scene.Renderer.UnusableEffects);
        scene.HasMipmaps = true;
        Assert.Equal(["255 0 0"], scene.Render());
        Assert.Empty(scene.Renderer.UnusableEffects);
    }

    /// <summary>
    /// With nothing switched each draw has the states and the samplers that it had at the end of stage 4: these are what was written down then (f8f2b57). The pixels cannot be, as they hang on the graphics card; that they
    /// were the same was looked at once, for the two projects and scenes 1 to 3. And whoever switches to and fro is back at the same pixels.
    /// </summary>
    [Theory]
    [InlineData("before.pmm", "B9AF619C803C7B8A")]
    [InlineData("before_2.pmm", "70C0E9D95A191BCD")]
    public void Switches_Off_DrawAsStage4(string file, string expected)
    {
        var project = ProjectFiles.Open(RestRecordings.Get("look").PathOf(file));
        var player = Player(project);
        using var films = new BackdropFilms();
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films };
        var before = Pixels(PlayOptions.Usual);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', renderer.Log.Draws.Select(Line)))))[..16]);
        foreach (var options in new[] { PlayOptions.Usual with { IsWireframe = true }, PlayOptions.Usual with { HasMipmaps = false } })
        {
            Assert.NotEqual(before, Pixels(options));
            Assert.Equal(before, Pixels(PlayOptions.Usual));
        }

        byte[] Pixels(PlayOptions options)
        {
            player.Options = options;
            GpuTexture picture = null!;
            for (var i = 0; i < FrameRenderer.FramesUntilStill; i++)
            {
                picture = renderer.Render(player.Evaluate(0, playing: true));
            }

            return gpu.Gpu.ReadBack(picture);
        }

        static string Line(LogDraw draw) => FormattableString.Invariant($"{draw.Object} {draw.Material} {draw.Technic} {draw.Technique} {draw.Pass} {draw.Primitives} {draw.States} ")
            + string.Join(' ', draw.Textures.Select(texture => FormattableString.Invariant($"{texture.Register} {texture.Sampler}")));
    }

    /// <summary>What is written into a picture has the lines too, as recorded; in the size of the project, whatever the window shows, and also while that rests. Afterwards the window draws its own again.</summary>
    [Fact]
    public async Task Wireframe_IsInPictures()
    {
        Assert.SkipUnless(gpu.Gpu.Pipelines.HasNarrowLines, "このWindowsかグラフィックボードでは、線の太さをMMDに合わせられません。");
        var recording = RestRecordings.Get("look");
        await using var stand = await Stand.Open(gpu.Gpu, () => ProjectFiles.Open(recording.PathOf("before.pmm")));
        stand.Session.Options = PlayOptions.Usual with { IsWireframe = true };
        stand.WaitUntilStill();
        var taken = await stand.Within(stand.Session.Picture());
        var expected = recording.Picture(Lines);
        var result = ImageCompare.Compare(expected, new Image(taken!.Image.Width, taken.Image.Height, taken.Image.Rgba), [.. Enumerable.Repeat(true, expected.Width * expected.Height)]);
        Assert.True(result is { MaskedMean: <= 2, WorstBlock: <= 12 }, $"{result}");
        stand.WaitUntilStill();
    }

    /// <summary>Films have the lines too, as recorded. And a film of a project that stands still all the time has all of its pictures, to the bit the same with and without 省エネモード.</summary>
    [Fact]
    public async Task Films_HaveTheLines_AndAllPictures()
    {
        using var folder = new TempFolder();
        await using var stand = await Stand.Open(gpu.Gpu);
        var plan = new FilmPlan(0, 9, 30, 64, 36, false, true);
        stand.WaitUntilStill();
        var rested = await Write("rested.avi");
        stand.WaitUntilStill();
        stand.Session.SavesEnergy = false;
        var usual = await Write("usual.avi");
        Assert.True(rested.AsSpan().SequenceEqual(usual));
        stand.Session.Options = PlayOptions.Usual with { IsWireframe = true };
        var lines = await Write("lines.avi");
        Assert.False(rested.AsSpan().SequenceEqual(lines));

        async Task<byte[]> Write(string name)
        {
            var file = Path.Combine(folder.Path, name);
            var result = await stand.Within(stand.Session.Export(plan, plan.OpenAvi(stand.Session.Project!, null), file, _ => { }, TestContext.Current.CancellationToken));
            Assert.Equal((FilmEnd.Done, 10), (result.End, result.Pictures));
            return File.ReadAllBytes(file);
        }
    }

    [Fact]
    public async Task SavesEnergy_DrawsNothingWhenStill()
    {
        await using var stand = await Stand.Open(gpu.Gpu);
        stand.WaitUntilStill();
        var (drawn, shown) = (stand.Screen.Count, stand.Session.Shown);
        stand.WaitForTurns(60);
        Assert.Equal((drawn, shown, true), (stand.Screen.Count, stand.Session.Shown, stand.Session.IsSavingEnergy));

        // The mouse over it is nothing to a project whose effects do not ask for it. And a film that plays is drawn in any case.
        stand.Session.Mouse.Press(System.Windows.Forms.MouseButtons.Left, new(5, 5), new(64, 36));
        stand.WaitForTurns(20);
        Assert.Equal(drawn, stand.Screen.Count);
        stand.Session.Playback!.Play();
        stand.WaitForTurns(30);
        Assert.True(stand.Screen.Count >= drawn + 25);
        Assert.False(stand.Session.IsSavingEnergy);
        stand.Session.Playback.Stop();
        stand.WaitUntilStill();
    }

    /// <summary>The clock goes on for the effects of a project that stands still, unless they want the time of the frame; and what adds up the pictures before never comes to an end that anybody could know.</summary>
    [Theory]
    [InlineData("float T : TIME;", true)]
    [InlineData("float T : ELAPSEDTIME;", true)]
    [InlineData("float T : TIME < bool SyncInEditMode = true; >;", false)]
    [InlineData("float T;", false)]
    public async Task SavesEnergy_FollowsMovingEffects(string time, bool moves)
    {
        var effect = $$"""
            {{time}}
            float4x4 Wvp : WORLDVIEWPROJECTION;
            float4 vs(float4 p : POSITION) : POSITION { return mul(p, Wvp); }
            float4 ps() : COLOR0 { return float4(frac(T), 0, 1, 1); }
            technique Main { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            technique MainSs < string MMDPass = "object_ss"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            """;
        await using var stand = await Stand.Open(gpu.Gpu, effect);
        await Check(stand, moves);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SavesEnergy_FollowsEffectsWithAPast(bool hasPast)
    {
        // Each picture a little more of the scene over what was there before; or all of it, cleared first.
        var effect = FxScene.PostHeader + FxScene.ScreenVs + $$"""
            float4 Clear; texture Color : RENDERCOLORTARGET; sampler S = sampler_state { texture = <Color>; };
            float4 some() : COLOR0 { return float4(1, 0, 0, 0.1); }
            float4 ps(float2 t : TEXCOORD0) : COLOR0 { return tex2D(S, t); }
            technique T < string Script = "ScriptExternal=Color; RenderColorTarget0=Color; {{(hasPast ? "" : "ClearSetColor=Clear; Clear=Color;")}} Pass=Add; RenderColorTarget0=; Pass=P;"; > {
                pass Add < string Script = "Draw=Buffer;"; > { ALPHABLENDENABLE = TRUE; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 some(); }
                pass P < string Script = "Draw=Buffer;"; > { ALPHABLENDENABLE = FALSE; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); }
            }
            """;
        await using var stand = await Stand.Open(gpu.Gpu, effect);
        await Check(stand, hasPast);
    }

    private static Task Check(Stand stand, bool moves)
    {
        if (!moves)
        {
            stand.WaitUntilStill();
            return Task.CompletedTask;
        }

        stand.WaitForTurns(20);
        var (drawn, turns) = (stand.Screen.Count, stand.Session.Turns);
        stand.WaitForTurns(60);
        Assert.Equal(stand.Session.Turns - turns, stand.Screen.Count - drawn, 2.0);
        Assert.False(stand.Session.IsSavingEnergy);
        Assert.Empty(stand.Session.UnusableEffects);
        return Task.CompletedTask;
    }

    /// <summary>
    /// A board that shows the picture before, in which there is the board again: each picture brings a change one board further in. With one that is four fifths of the picture wide, the old colour is still a third of
    /// it wide after five pictures.
    /// </summary>
    [Fact]
    public void SavesEnergy_FollowsAScreenInTheScreen()
    {
        const string effect = FxScene.Vs + """
            texture Shown : MATERIALTEXTURE; sampler S = sampler_state { texture = <Shown>; };
            void board(float4 p : POSITION, float2 t : TEXCOORD0, out float4 o : POSITION, out float2 u : TEXCOORD0) { o = p; u = t; }
            float4 ps(float2 t : TEXCOORD0) : COLOR0 { return float4(tex2D(S, t).rgb, 1); }
            technique T < string MMDPass = "object"; > { pass P { VertexShader = compile vs_3_0 board(); PixelShader = compile ps_3_0 ps(); } }
            """;
        using var scene = new FxScene(gpu, 128, 64) { ScreenCapture = ScreenCapture.Whole, Film = new object(), Background = Vector3.UnitX };
        scene.Add("board.x", effect, left: -0.8f, right: 0.8f, change: model =>
        {
            (model.Textures, model.TexturePaths, model.Materials[0].TextureIndex) = (["screen.bmp"], [null], 0);
            foreach (ref var vertex in model.Vertices.AsSpan())
            {
                vertex.Uv = new Vector2((vertex.Position.X / 1.6f) + 0.5f, 0.5f - (vertex.Position.Y / 2));
            }
        });
        byte[] last = [];
        Go();
        scene.Background = Vector3.UnitY;
        Go();

        // Blue, green, red in the middle of what was drawn last. The way through the boards rounds a little.
        Assert.True(last is [<= 3, >= 252, <= 3, _], string.Join(' ', last));
        gpu.CheckDebugLayer();

        void Go()
        {
            for (var i = 0; i < 60; i++)
            {
                var state = scene.Frame();
                if (!scene.Renderer.IsStill(state))
                {
                    last = gpu.Gpu.ReadBack(scene.Renderer.Render(state)).AsSpan(((32 * 128) + 64) * 4, 4).ToArray();
                }
            }
        }
    }

    /// <summary>With antialiasing the scene gets into the texture of an effect by another way. A model that reads it before it is written has the picture before, unless it is cleared; without antialiasing the scene itself clears it.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void SavesEnergy_FollowsAModelThatReadsThePictureBefore(bool antialias, bool isCleared, bool hasPast)
    {
        var post = FxScene.PostHeader + FxScene.ScreenVs + $$"""
            shared texture Both : RENDERCOLORTARGET; sampler S = sampler_state { texture = <Both>; };
            float4 ps(float2 t : TEXCOORD0) : COLOR0 { return tex2D(S, t); }
            technique T < string Script = "RenderColorTarget0=Both; {{(isCleared ? "Clear=Color; Clear=Depth;" : "Clear=Depth;")}} ScriptExternal=Color; RenderColorTarget0=; Pass=P;"; >
            { pass P < string Script = "Draw=Buffer;"; > { ALPHABLENDENABLE = FALSE; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); } }
            """;
        const string own = FxScene.Vs + """
            shared texture Both : RENDERCOLORTARGET; sampler S = sampler_state { texture = <Both>; };
            float4 more() : COLOR0 { return float4(tex2D(S, 0.5).r * 0.9 + 0.1, 0, 0, 1); }
            technique T < string MMDPass = "object"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 more(); } }
            """;
        using var scene = new FxScene(gpu, 64, 64) { Antialias = antialias };
        scene.Add("own.pmx", own);
        scene.Add("post.x", post);
        for (var i = 0; i < 20; i++)
        {
            var state = scene.Frame();
            scene.Renderer.IsStill(state);
            scene.Renderer.Render(state);
        }

        Assert.Empty(scene.Renderer.Warnings);
        Assert.Equal(!hasPast, scene.Renderer.IsStill(scene.Frame()));
        gpu.CheckDebugLayer();
    }

    /// <summary>The film behind the scene: at another frame there is rest only with the right picture of it, however slowly it is read.</summary>
    [Fact]
    public async Task SavesEnergy_WaitsForTheFilm()
    {
        await using var stand = await Stand.Open(gpu.Gpu, FilmProject, TimeSpan.FromMilliseconds(80));
        stand.Screen.Keeps = gpu.Gpu;
        var seen = new List<byte[]>();
        foreach (var frame in new[] { 0, 20, 7, 40 })
        {
            stand.HasToDraw($"frame {frame}", () => stand.Session.Playback!.Seek(frame == 0 ? 1 : frame));
            var rested = stand.Screen.Last!;
            Assert.DoesNotContain(seen, picture => picture.AsSpan().SequenceEqual(rested));
            seen.Add(rested);
            stand.HasToDraw("again", stand.Session.DrawAgain);
            Assert.True(rested.AsSpan().SequenceEqual(stand.Screen.Last));
        }
    }

    /// <summary>A film that was not waited for, as another project was ready, is right again with the next picture. That another project was given up must not keep this one from resting for ever.</summary>
    [Fact]
    public async Task SavesEnergy_AfterAHurriedFilm_RestsAgain()
    {
        await using var stand = await Stand.Open(gpu.Gpu, FilmProject);
        stand.WaitUntilStill();
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var current = typeof(PlayerSession).GetField("_current", Own)!.GetValue(stand.Session)!;
        stand.HasToDraw("hurried", () => ((BackdropFilms)current.GetType().GetField("_films", Own)!.GetValue(current)!).HasHurried = true);
    }

    private static Project FilmProject() => BackdropTests.Open(
        OutputRecordings.Get(Motions.OutputRecipes.Backdrop).PathOf("before.pmm"), s => s with { Film = new PmmBackground(BackdropTests.Part("grid30.avi"), 0, 0, 4, true) });

    /// <summary>An effect that asks for the mouse is drawn anew when that moves or a button is pressed, and only then.</summary>
    [Fact]
    public async Task SavesEnergy_FollowsTheMouse()
    {
        const string effect = """
            float2 M : MOUSEPOSITION; float4 L : LEFTMOUSEDOWN;
            float4x4 Wvp : WORLDVIEWPROJECTION;
            float4 vs(float4 p : POSITION) : POSITION { return mul(p, Wvp); }
            float4 ps() : COLOR0 { return float4(M, L.z, 1); }
            technique Main { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            technique MainSs < string MMDPass = "object_ss"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            """;
        await using var stand = await Stand.Open(gpu.Gpu, effect);
        stand.HasToDraw("pressed", () => stand.Session.Mouse.Press(System.Windows.Forms.MouseButtons.Left, new(5, 5), new(64, 36)));
        stand.HasToDraw("elsewhere", () => stand.Session.Mouse.Press(System.Windows.Forms.MouseButtons.Left, new(9, 5), new(64, 36)));
    }

    [Fact]
    public async Task SavesEnergy_Off_GoesOn()
    {
        await using var stand = await Stand.Open(gpu.Gpu);
        stand.WaitUntilStill();
        stand.Session.SavesEnergy = false;
        stand.WaitForTurns(2);
        var (drawn, turns) = (stand.Screen.Count, stand.Session.Turns);
        stand.WaitForTurns(60);
        Assert.Equal(stand.Session.Turns - turns, stand.Screen.Count - drawn, 2.0);
        Assert.False(stand.Session.IsSavingEnergy);
        stand.Session.SavesEnergy = true;
        stand.WaitUntilStill();
    }

    /// <summary>All that can change a picture while nothing plays. After each one there is rest again.</summary>
    [Fact]
    public async Task SavesEnergy_MissesNoChange()
    {
        const string effect = "#include \"part.fxh\"\n" + """
            float4x4 Wvp : WORLDVIEWPROJECTION;
            float4 vs(float4 p : POSITION) : POSITION { return mul(p, Wvp); }
            float4 ps() : COLOR0 { return float4(Colour, 1); }
            technique Main { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            technique MainSs < string MMDPass = "object_ss"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            """;
        using var folder = new TempFolder();
        folder.Write("part.fxh", "#define Colour float3(1, 0, 0)\n"u8.ToArray());
        await using var stand = await Stand.Open(gpu.Gpu, effect, folder);
        var (session, screen) = (stand.Session, stand.Screen);
        stand.HasToDraw("size", () => screen.Size = new(80, 40));
        stand.HasToDraw("frame", () => session.Playback!.Seek(5));
        stand.HasToDraw("frame 0", () => session.Playback!.Seek(0));
        stand.HasToDraw("edit", () => session.Use(PoseEdits.SetBone(session.Project!.Document, 0, 0, new Vector3(1, 0, 0), Quaternion.Identity)));
        stand.HasToDraw("light", () => session.Use(session.Project!.Document with { LightNow = session.Project.Document.LightNow with { Color = new Vector3(0.1f, 0.2f, 0.3f) } }));
        stand.HasToDraw("setting", () => session.Use(session.Project!.Document with { Settings = session.Project.Document.Settings with { HasBlackBackground = !session.Project.Document.Settings.HasBlackBackground } }));
        stand.HasToDraw("camera of the window", () => session.Look = new StandingLook(new CameraValues { Distance = -30, FieldOfView = 0.5f, IsPerspective = true }, null, null));
        stand.HasToDraw("marks", () => session.Look = session.Look! with { Overlay = _ => new OverlayState([OverlayShape.Disc(new(5, 5), 3, Vector4.One)]) });
        stand.HasToDraw("no marks", () => session.Look = null);
        foreach (var options in new[]
        {
            PlayOptions.Usual with { Antialiases = false }, PlayOptions.Usual with { IsTranslucent = true }, PlayOptions.Usual with { HidesModels = true }, PlayOptions.Usual with { HasFineShadows = true },
            PlayOptions.Usual with { UsesEffects = false }, PlayOptions.Usual with { IsWireframe = true }, PlayOptions.Usual with { HasMipmaps = false }, PlayOptions.Usual,
        })
        {
            stand.HasToDraw($"{options}", () => session.Options = options);
        }

        stand.HasToDraw("pictures read again", session.ReloadTextures);
        stand.HasToDraw("background read again", session.ReloadBackdrops);
        stand.HasToDraw("effects read again", session.UpdateEffects);
        stand.HasToDraw("effect saved", () => folder.Write("part.fxh", "#define Colour float3(0, 1, 0)\n// longer\n"u8.ToArray()));

        // While they are not followed nothing comes of it, and with the switch all of it.
        session.FollowsEffectFiles = false;
        stand.WaitForTurns(5);
        folder.Write("part.fxh", "#define Colour float3(0, 1, 1)\n// longer still\n"u8.ToArray());
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Assert.True(session.IsSavingEnergy);
        stand.HasToDraw("effects followed", () => session.FollowsEffectFiles = true);
        stand.HasToDraw("asked for", session.DrawAgain);
        stand.HasToDraw("not seen", () => screen.IsUnseen = true, () => screen.IsUnseen = false);
        stand.HasToDraw("hidden and back", () =>
        {
            screen.IsHidden = true;
            Assert.True(SpinWait.SpinUntil(() => session.IsResting, Patience));
            screen.IsHidden = false;
        });
        Assert.NotNull(await stand.Within(session.Picture()));
        stand.HasToDraw("after a picture", () => _ = session.Picture());
        stand.HasToDraw("another project", () => _ = session.Open(ProjectPlayTests.Write(folder, "b"), folder.Path));
        Assert.Null(session.Failure);
        gpu.CheckDebugLayer();
    }

    /// <summary>A picture behind the scene, which comes from a file: another place, another file, off and on.</summary>
    [Fact]
    public async Task SavesEnergy_FollowsWhatIsBehindTheScene()
    {
        var recording = RestRecordings.Get("look");
        await using var stand = await Stand.Open(gpu.Gpu, () => ProjectFiles.Open(recording.PathOf("before.pmm")));
        var session = stand.Session;
        stand.HasToDraw("place", () => Change(picture => picture with { X = 5 }));
        stand.HasToDraw("off", () => Change(picture => picture with { IsShown = false }));
        stand.HasToDraw("on", () => Change(picture => picture with { IsShown = true }));

        void Change(Func<PmmBackground, PmmBackground> change) =>
            session.Use(session.Project!.Document with { Settings = session.Project.Document.Settings with { Picture = change(session.Project.Document.Settings.Picture) } });
    }

    /// <summary>常に演算: what swings goes on for a while after a bone was moved, though the project stands still and nobody touches anything any more. The pictures follow it.</summary>
    [Fact]
    public async Task SavesEnergy_FollowsPhysics()
    {
        using var folder = new TempFolder();
        await using var stand = await Stand.Open(gpu.Gpu, () => FilmExportTests.Pendulum(folder, 1));
        var poses = new System.Collections.Concurrent.ConcurrentQueue<Matrix4x4[]>();
        stand.WaitForTurns(10);
        stand.Session.Use(PoseEdits.SetBone(stand.Session.Project!.Document, 0, 0, new Vector3(2, 0, 0), Quaternion.Identity));
        stand.WaitForTurns(5);
        stand.Screen.Drawing = state => poses.Enqueue([.. state.Objects.SelectMany(item => item.Pose.Worlds.ToArray())]);
        stand.WaitForTurns(40);
        stand.Screen.Drawing = null;
        var drawn = poses.ToArray();
        TestContext.Current.TestOutputHelper!.WriteLine($"{drawn.Length} pictures, {drawn.Zip(drawn.Skip(1)).Count(pair => !pair.First.AsSpan().SequenceEqual(pair.Second))} with another pose than the one before");
        Assert.True(drawn.Zip(drawn.Skip(1)).Count(pair => !pair.First.AsSpan().SequenceEqual(pair.Second)) > 25);

        // Without physics there is rest at once.
        stand.Session.Use(stand.Session.Project!.Document with { Settings = stand.Session.Project.Document.Settings with { PhysicsMode = 0 } });
        stand.WaitUntilStill();
    }

    /// <summary>Nobody draws, so nothing else would tell that the graphics card is gone. With Windows' software renderer, whose device can be taken away.</summary>
    [Fact]
    public async Task SavesEnergy_NoticesALostGpu()
    {
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var warp = Gpu.Create(debug: true, warp: true);
        await using var stand = await Stand.Open(warp);
        var told = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        stand.Session.GpuLost += told.Enqueue;
        stand.WaitUntilStill();
        var drawn = stand.Screen.Count;
        stand.Screen.Waiting = () =>
        {
            stand.Screen.Waiting = null;
            stand.Session.Gpu.Flush();
            using var device = stand.Session.Gpu.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>();
            device.RemoveDevice();
        };
        Assert.True(SpinWait.SpinUntil(() => !told.IsEmpty && stand.Screen.Count > drawn, Patience));
        Assert.Equal([true], told);
        stand.WaitUntilStill();
    }

    /// <summary>Whatever a picture is made of counts. A property that comes later and is forgotten there would let a change go unnoticed.</summary>
    [Fact]
    public void StillPicture_KnowsEverything()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", FxScene.Solid("1, 0, 0, 1"), bones: [Vector3.Zero]);
        var frame = scene.Frame();
        var (still, wishes) = (new StillPicture(), new PictureWishes { Clock = true, Mouse = true });
        Same();
        List<string> forgotten = [];
        foreach (var property in typeof(FrameState).GetProperties().Where(p => p.Name is not (nameof(FrameState.Warnings) or nameof(FrameState.Objects))))
        {
            Try(frame, property);
        }

        foreach (var property in typeof(ObjectState).GetProperties().Where(p => p.CanWrite && p.Name != nameof(ObjectState.Pose)))
        {
            Try(frame.Objects[0], property);
        }

        foreach (var property in typeof(MaterialState).GetProperties())
        {
            Try(frame.Objects[0].Materials[0], property);
        }

        Assert.Empty(forgotten);
        frame.Objects[0].Pose.Moves[0] = Vector3.One;
        frame.Objects[0].Pose.SolveBeforePhysics();
        frame.Objects[0].Pose.SolveAfterPhysics();
        Assert.False(still.Take(frame, null, wishes));
        Same();

        // Only what somebody asks for.
        wishes.Clear();
        still.Take(frame, null, wishes);
        frame.Mouse = frame.Mouse with { Place = new(3, 3) };
        Assert.True(still.Take(frame, null, wishes));
        scene.Add("b.pmx");
        Assert.False(still.Take(scene.Frame(), null, wishes));

        void Same()
        {
            still.Take(frame, null, wishes);
            Assert.True(still.Take(frame, null, wishes));
        }

        void Try(object owner, System.Reflection.PropertyInfo property)
        {
            var before = property.GetValue(owner);
            property.SetValue(owner, Another(property.PropertyType, before, property.Name));
            if (still.Take(frame, null, wishes))
            {
                forgotten.Add($"{owner.GetType().Name}.{property.Name}");
            }

            property.SetValue(owner, before);
            Same();
        }
    }

    private static object? Another(Type type, object? value, string name) => value switch
    {
        bool flag => !flag,
        int number => number + 1,
        float number => number + 1,
        Vector3 vector => vector + Vector3.One,
        Vector4 vector => vector + Vector4.One,
        Matrix4x4 matrix => matrix * 2,
        ShadowMode => ShadowMode.Mode2,
        ScreenCapture => ScreenCapture.Film,
        Camera => new Camera(Vector3.One, 3, Vector3.Zero, 1, 1),
        Light light => light with { Length = 3 },
        MouseState mouse => mouse with { Right = new MouseButton(default, true, 1) },
        EffectAssignment[] => new[] { new EffectAssignment("main", null, [0]) },
        System.Collections.Immutable.ImmutableArray<BackdropState> => System.Collections.Immutable.ImmutableArray.Create(new BackdropState("a", false, 0, 0, 1, 0)),
        string text => text + "x",
        null when type == typeof(string) => "x",
        null when type == typeof(object) => new object(),
        null when type == typeof(ClockTime?) => new ClockTime(1, 1),
        null when type == typeof(AccessoryValues?) => default(AccessoryValues),
        null when type == typeof(BackdropState) => new BackdropState("a", true, 0, 0, 1, 0),
        null when type == typeof(OwnEffects) => new OwnEffects([], [], []),
        null when type == typeof(System.Collections.Immutable.ImmutableArray<EffectTab>?) => System.Collections.Immutable.ImmutableArray.Create(new EffectTab("a", "b")),
        _ => throw new NotSupportedException($"{name}: {type}. Give it another value here, and take it up in StillPicture."),
    };

    /// <summary>As recorded: 省エネモード is remembered; the other two are as usual again after a start. Opening another project, or the same again, changes none of them. The menu says what is switched.</summary>
    [Fact]
    public void Options_AreRemembered()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "settings.json");
        Assert.Equal((new PlayOptions(IsWireframe: false, HasMipmaps: true), true), (PlayOptions.Usual, new WindowOptions().SavesEnergy));
        var project = ProjectPlayTests.Write(folder, "a");
        using (var window = new PlayerWindow(gpu.Gpu, file, null, folder.Path))
        {
            Assert.Equal((false, true, true), State(window));
            window.Open(project);
            window.Run(Command.Wireframe);
            window.Run(Command.Mipmaps);
            window.Run(Command.SaveEnergy);
            Assert.Equal((true, false, false), State(window));
            window.Open(ProjectPlayTests.Write(folder, "b"));
            window.Open(project);
            Assert.Equal((true, false, false), State(window));
            Assert.Equal((true, false, false), (window.Session.Options.IsWireframe, window.Session.Options.HasMipmaps, window.Session.SavesEnergy));
        }

        using (var window = new PlayerWindow(gpu.Gpu, file, null, folder.Path))
        {
            Assert.Equal((false, true, false), State(window));
            Assert.Equal((false, true, false), (window.Session.Options.IsWireframe, window.Session.Options.HasMipmaps, window.Session.SavesEnergy));
            window.Run(Command.SaveEnergy);
        }

        Assert.True(new PlayerSettings(file).Window.SavesEnergy);
        Assert.DoesNotContain("ipmap", File.ReadAllText(file));
        Assert.DoesNotContain("ireframe", File.ReadAllText(file));

        static (bool, bool, bool) State(PlayerWindow window) => window.Get(form =>
        {
            form.Menu.Show(form.Editor.Edit);
            return (Is(Command.Wireframe), Is(Command.Mipmaps), Is(Command.SaveEnergy));

            bool Is(Command command) => form.Menu.ItemOf(command) is { Enabled: true } item ? item.Checked : throw new InvalidOperationException($"{command} is grey.");
        });
    }

    /// <summary>In the real window: it comes to rest and says so, a look with the mouse wakes it, and so does what Windows wants painted.</summary>
    [Fact]
    public void Window_Rests_AndSaysSo()
    {
        using var folder = new TempFolder();
        using var window = new PlayerWindow(gpu.Gpu, Path.Combine(folder.Path, "settings.json"), null, folder.Path);
        window.Open(ProjectPlayTests.Write(folder, "a"));
        Rest();
        var shown = window.Session.Shown;
        window.Do(form => form.Picture.Invalidate());
        window.WaitUntil(form => form.Session.Shown > shown);
        Rest();
        shown = window.Session.Shown;
        window.Resize(form => form.Width -= 40);
        window.WaitUntil(form => form.Session.Shown > shown);
        Rest();
        window.Run(Command.SaveEnergy);
        window.WaitUntil(form => form.Bar.Rate is var rate && rate != Texts.RestingRate && rate.EndsWith(" fps", StringComparison.Ordinal));

        void Rest() => window.WaitUntil(form => form.Session.IsSavingEnergy && form.Bar.Rate == Texts.RestingRate);
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>A session with 省エネモード and a screen that is none.</summary>
    internal sealed class Stand : IAsyncDisposable
    {
        public required Screen Screen { get; init; }

        public required PlayerSession Session { get; init; }

        public static Task<Stand> Open(Gpu gpu, string? effect = null, TempFolder? folder = null)
        {
            var own = folder is null ? new TempFolder() : null;
            var file = ProjectPlayTests.Write(folder ?? own!, "a", effect);
            return Open(gpu, session => session.Open(file, Path.GetDirectoryName(file)!), own);
        }

        public static Task<Stand> Open(Gpu gpu, Func<Project> load, TimeSpan reading = default) => Open(gpu, session => session.Open(load), null, reading);

        private static async Task<Stand> Open(Gpu gpu, Func<PlayerSession, Task<OpeningResult>> open, TempFolder? folder, TimeSpan reading = default)
        {
            var screen = new Screen();
            var session = new PlayerSession(gpu, _ => screen, () => new ProjectPlayTests.Mute()) { SavesEnergy = true, ReadingBackdrop = _ => Thread.Sleep(reading) };
            var stand = new Stand { Session = session, Screen = screen, Folder = folder };
            Assert.Equal(new OpeningResult(Opening.Done), await stand.Within(open(session)));
            return stand;
        }

        public TempFolder? Folder { get; init; }

        public Task<T> Within<T>(Task<T> task) => task.WaitAsync(Patience, TestContext.Current.CancellationToken);

        public void WaitForTurns(int count)
        {
            var until = Session.Turns + count;
            Wait(() => Session.Turns >= until, "No turns.");
        }

        public void WaitUntilStill()
        {
            WaitForTurns(2);
            Wait(() => Session.IsSavingEnergy, "It does not come to rest.");
        }

        /// <param name="end">What ends it, when it would go on.</param>
        public void HasToDraw(string what, Action change, Action? end = null)
        {
            WaitUntilStill();
            var drawn = Screen.Count;
            change();
            Wait(() => Screen.Count > drawn, $"Not drawn: {what}.");
            end?.Invoke();
            WaitUntilStill();
        }

        private void Wait(Func<bool> isSo, string otherwise)
        {
            Assert.True(SpinWait.SpinUntil(() => isSo() || Session.Failure is not null, TimeSpan.FromSeconds(20)), otherwise);
            Assert.Null(Session.Failure);
        }

        public ValueTask DisposeAsync()
        {
            Session.Dispose();
            Folder?.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class Screen : IPlayerScreen
    {
        private int _count;
        private volatile bool _isHidden, _isUnseen;

        public System.Drawing.Size Size { get; set; } = new(64, 36);

        public bool IsHidden
        {
            get => _isHidden;
            set => _isHidden = value;
        }

        public bool IsUnseen
        {
            get => _isUnseen;
            set => _isUnseen = value;
        }

        public Action? Waiting { get; set; }

        public Action<FrameState>? Drawing { get; set; }

        public int Count => Volatile.Read(ref _count);

        /// <summary>Whoever is to read each picture back, into <see cref="Last"/>.</summary>
        public Gpu? Keeps { get; set; }

        public byte[]? Last { get; private set; }

        public bool NeedsPicture => IsUnseen;

        public System.Drawing.Size? WaitForTurn()
        {
            Waiting?.Invoke();
            Thread.Sleep(1);
            return IsHidden ? null : Size;
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            var picture = overlay is null ? renderer.Render(state) : renderer.Render(state, overlay);
            Last = Keeps?.ReadBack(picture) ?? Last;
            Drawing?.Invoke(state);
            Interlocked.Increment(ref _count);
        }

        public void Dispose()
        {
        }
    }

    private static ProjectPlayer Player(Project project) => new(project) { Size = (project.Width, project.Height) };

    private Image Draw(Project project, PlayOptions options)
    {
        var player = Player(project);
        player.Options = options;
        using var films = new BackdropFilms();
        using var renderer = new FrameRenderer(gpu.Gpu, shaders.Cache) { BackdropFilms = films, KeepsLog = false };
        return BackdropTests.Read(gpu.Gpu, renderer.Render(player.Evaluate(0, playing: true)));
    }
}
