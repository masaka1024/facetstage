using System.Drawing;
using System.Numerics;
using System.Text;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The marks over the picture are for whoever edits, and for nothing and nobody else.</summary>
[Collection(GpuCollection.Name)]
public sealed class OverlayTests(GpuFixture gpu) : IDisposable
{
    private const int Width = 64, Height = 32;
    private static readonly Vector4 Red = new(1, 0, 0, 1);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static readonly OverlayState All = new([OverlayShape.Line(new Vector2(-10, Height / 2), new Vector2(Width + 10, Height / 2), 100, Red)])
    {
        Bodies = [new FacetStage.Scene.BodyMark(0, 0, 0, Vector3.One, Matrix4x4.Identity, true)],
    };

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private byte[] Read(GpuTexture picture) => gpu.Gpu.ReadBack(picture);

    /// <summary>Blue, green, red.</summary>
    private static (byte B, byte G, byte R) At(byte[] pixels, int x, int y) => (pixels[((y * Width) + x) * 4], pixels[(((y * Width) + x) * 4) + 1], pixels[(((y * Width) + x) * 4) + 2]);

    [Fact]
    public void Shapes_AreWhereTheyShouldBe()
    {
        using var scene = new FxScene(gpu, Width, Height);
        scene.Add("a.pmx", FxScene.Solid("0, 1, 0, 1"));
        var pixels = Read(scene.Renderer.Render(scene.Frame(), new OverlayState(
        [
            OverlayShape.Line(new Vector2(4, 4), new Vector2(20, 4), 3, Red),
            OverlayShape.Ring(new Vector2(40, 16), 10, 3, Red),
            OverlayShape.Disc(new Vector2(10, 20), 4, new Vector4(0, 0, 1, 1)),
            OverlayShape.Triangle(new Vector2(54, 4), new Vector2(62, 4), new Vector2(58, 14), new Vector4(1, 1, 1, 0.5f)),
        ])));

        Assert.Equal((0, 0, 255), At(pixels, 12, 4));
        Assert.Equal((0, 255, 0), At(pixels, 12, 9));
        Assert.Equal((0, 0, 255), At(pixels, 50, 16));
        Assert.Equal((0, 0, 255), At(pixels, 40, 6));
        Assert.Equal((0, 255, 0), At(pixels, 40, 16));
        Assert.Equal((255, 0, 0), At(pixels, 10, 20));
        var (b, g, r) = At(pixels, 58, 7);
        Assert.InRange(b, 126, 129);
        Assert.InRange(r, 126, 129);
        Assert.Equal(255, g);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Overlay_IsNotInTheOutput()
    {
        using var scene = new FxScene(gpu, Width, Height);
        scene.Add("a.pmx", FxScene.Solid("0, 1, 0, 1"));
        var before = Read(scene.Renderer.Render(scene.Frame()));
        var covered = Read(scene.Renderer.Render(scene.Frame(), All));
        Assert.Equal((0, 0, 255), At(covered, 30, 16));
        Assert.Equal(before, Read(scene.Renderer.Render(scene.Frame())));

        // An empty one is none.
        Assert.Equal(before, Read(scene.Renderer.Render(scene.Frame(), new OverlayState([]))));

        // Nor what the scene itself was drawn to, of which films and pictures are made: only the copy for the window has it.
        var drawn = scene.Renderer.Render(scene.Frame());
        var window = scene.Renderer.Render(scene.Frame(), All);
        Assert.NotSame(drawn, window);
        Assert.Equal((0, 0, 255), At(Read(window), 30, 16));
        Assert.Equal(before, Read(drawn));
        gpu.CheckDebugLayer();
    }

    /// <summary>The file and the stored targets of "render", against what a renderer has that shows marks with every picture.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Overlay_IsNotInTheFiles(bool antialias)
    {
        _folder.Write("板.x", Encoding.ASCII.GetBytes("""
            xof 0303txt 0032
            Mesh { 3; -5;-5;0;, 0;8;0;, 5;-5;0;; 1; 3;0,1,2;; MeshMaterialList { 1; 1; 0;; Material { 0;0;0;1;; 0;0;0;0;; 0;1;0;; } } }
            """));
        var file = _folder.Write("場面.json", Encoding.UTF8.GetBytes($$"""
            {
              "width": {{Width}}, "height": {{Height}}, "selfShadow": 1, "background": [0, 0, 255], "antialias": {{(antialias ? "true" : "false")}},
              "camera": { "target": [0, 0, 0], "distance": 45, "rotation": [0, 0, 0], "fov": 30 },
              "light": { "direction": [-0.5, -1, 0.5], "color": [0.602, 0.602, 0.602] },
              "objects": [ { "file": "板.x" } ]
            }
            """));
        var (output, targets) = (Path.Combine(_folder.Path, "絵.png"), Path.Combine(_folder.Path, "絵"));
        var (code, text) = ViewerProgram.Run("render", file, "--out", output, "--log", Path.Combine(_folder.Path, "絵.json"), "--dump-rt", targets);
        Assert.True(code == 0, text);

        var scene = SceneFile.Load(file);
        var state = StillScene.Build(scene, TestData.Find(scene.Folder));
        using var renderer = new FrameRenderer(gpu.Gpu);
        var (plain, covered) = (new List<TargetDump>(), new List<TargetDump>());
        var drawn = renderer.Render(state, plain);
        var window = renderer.Render(state, covered, All);
        Assert.Equal((0, 0, 255), At(Read(window), 30, 16));

        var expected = ImageLoader.Load(output);
        var got = gpu.Gpu.ReadImage(drawn);
        Assert.Equal((expected.Width, expected.Height), (got.Width, got.Height));
        Assert.Equal(expected.Rgba, got.Rgba);
        Assert.NotEmpty(covered);
        Assert.Equal(Directory.GetFiles(targets).Length, covered.Count);
        for (var i = 0; i < covered.Count; i++)
        {
            var stored = File.ReadAllBytes(Path.Combine(targets, TargetDump.FileName(i)));
            Assert.Equal(stored[^covered[i].Pixels.Length..], covered[i].Pixels);
            Assert.Equal(plain[i].Pixels, covered[i].Pixels);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>One effect shows what it kept of the pictures before, an accessory the whole picture before. Neither ever sees a mark.</summary>
    [Fact]
    public void Overlay_IsNotSeenByEffects()
    {
        var plain = Draw(null);
        Assert.Equal(plain, Draw(All));

        List<byte[]> Draw(OverlayState? overlay)
        {
            using var scene = new FxScene(gpu, Width, Height) { ScreenCapture = ScreenCapture.Whole, Film = this };
            scene.Add("a.pmx", FxScene.Solid("0, 1, 0, 1"), right: 0);
            scene.Add("stage.x", left: 0, change: model => (model.Textures, model.TexturePaths, model.Materials[0].TextureIndex) = (["screen.bmp"], [null], 0))
                .Materials[0] = new MaterialState { Diffuse = Vector4.One, Ambient = Vector3.One };
            scene.Add("post.x", FxScene.PostHeader + FxScene.ScreenVs + """
                texture2D Scene : RENDERCOLORTARGET < float2 ViewPortRatio = {1, 1}; string Format = "A8R8G8B8"; >;
                texture2D Old : RENDERCOLORTARGET < float2 ViewPortRatio = {1, 1}; string Format = "A8R8G8B8"; >;
                sampler S = sampler_state { texture = <Scene>; };
                sampler O = sampler_state { texture = <Old>; };
                float4 keep(float2 t : TEXCOORD0) : COLOR0 { return tex2D(S, t); }
                float4 both(float2 t : TEXCOORD0) : COLOR0 { return (tex2D(S, t) + tex2D(O, t)) / 2; }
                technique T < string Script = "RenderColorTarget0=Scene; ScriptExternal=Color; RenderColorTarget0=; Pass=Both; RenderColorTarget0=Old; Pass=Keep; RenderColorTarget0=;"; > {
                  pass Both < string Script = "Draw=Buffer;"; > { VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 both(); }
                  pass Keep < string Script = "Draw=Buffer;"; > { VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 keep(); }
                }
                """);
            var pictures = new List<byte[]>();
            for (var i = 0; i < 4; i++)
            {
                if (overlay is not null)
                {
                    Assert.Equal((0, 0, 255), At(Read(scene.Renderer.Render(scene.Frame(), overlay)), 30, 16));
                }
                else
                {
                    scene.Renderer.Render(scene.Frame());
                }

                pictures.Add(Read(scene.Renderer.Render(scene.Frame())));
            }

            Assert.Empty(scene.Renderer.Warnings);
            gpu.CheckDebugLayer();
            return pictures;
        }
    }

    private sealed class Screen : IPlayerScreen
    {
        private int _count;

        public (OverlayState? Overlay, Camera Camera) Last { get; private set; }

        public Size? WaitForTurn()
        {
            Thread.Sleep(2);
            return new Size(Width, Height);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            renderer.Render(state);
            Last = (overlay, state.Camera);
            Interlocked.Increment(ref _count);
        }

        public void WaitForPictures()
        {
            var until = Volatile.Read(ref _count) + 3;
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _count) >= until, Patience), "No pictures.");
        }

        public void Dispose()
        {
        }
    }

    /// <summary>A playing film is seen as the project has it: without marks and through its own camera.</summary>
    [Fact]
    public async Task Overlay_OnlyWhileTheFilmStands()
    {
        var screen = new Screen();
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute());
        await session.Open(ProjectPlayTests.Write(_folder, "a"), _folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken);
        var own = new CameraValues(new Vector3(1, 2, 3), 20, new Vector3(0, 1, 0), 1, true);
        var made = 0;
        session.Use(new NowValues(session.Project!.Document).WhenOpened());
        session.Look = new StandingLook(own, null, pose =>
        {
            made++;
            Assert.Equal(own.Target, pose.Camera.Target);
            return All;
        });
        screen.WaitForPictures();
        Assert.Equal((All, own.Target, own.Distance), (screen.Last.Overlay, screen.Last.Camera.Target, screen.Last.Camera.Distance));

        // The same picture needs no other marks.
        var before = made;
        screen.WaitForPictures();
        Assert.Equal(before, made);

        session.Playback!.Play();
        screen.WaitForPictures();
        Assert.Null(screen.Last.Overlay);
        Assert.NotEqual(own.Target, screen.Last.Camera.Target);
        Assert.NotEqual(own.Target, session.Pose!.Camera.Target);
        session.Playback.Stop();
        screen.WaitForPictures();
        Assert.Equal(own.Target, screen.Last.Camera.Target);
        session.Look = null;
        screen.WaitForPictures();
        Assert.Equal((null, true), (screen.Last.Overlay, own.Target != screen.Last.Camera.Target));
    }
}
