using System.Numerics;
using FacetStage.Fx;
using FacetStage.Render;
using static FacetStage.Tests.FxScene;

namespace FacetStage.Tests;

/// <summary>
/// Targets and depth buffers that do not fit each other, as measured with d3d9.dll: every call succeeds. A clear reaches all of
/// each surface that lies in the viewport, a draw only what all of them have in common.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FxTargetTests(GpuFixture gpu)
{
    private const string Red = "255 0 0";
    private const string Green = "0 255 0";
    private const string Blue = "0 0 255";

    /// <summary>The measured areas, from (0, 0): width and height of what the clear and the draw reach in both targets.</summary>
    [Theory]
    [InlineData("128x128", "", "64x64", true, "64x64", "")]
    [InlineData("128x32", "", "64x64", true, "64x32", "")]
    [InlineData("32x128", "", "64x64", true, "32x64", "")]
    [InlineData("64x64", "", "128x128", true, "64x64", "")]
    [InlineData("64x64", "32x32", "", false, "32x32", "32x32")]
    [InlineData("64x64", "128x128", "", false, "64x64", "64x64")]
    [InlineData("128x32", "32x128", "", false, "32x32", "32x32")]
    [InlineData("64x64", "32x32", "48x48", true, "32x32", "32x32")]
    [InlineData("64x64", "128x128", "48x48", true, "48x48", "48x48")]

    // Not as measured: D3D9 takes the depth buffer into account even when nobody uses it. MMD's is as large as the window, so
    // that would never be seen there.
    [InlineData("128x128", "", "64x64", false, "128x128", "")]
    [InlineData("64x64", "128x128", "48x48", false, "64x64", "64x64")]
    public void Draw_ReachesTheCommonArea(string first, string second, string depth, bool usesDepth, string firstArea, string secondArea)
    {
        const string twoColours = "void ps(out float4 a : COLOR0, out float4 b : COLOR1) { a = float4(1, 0, 0, 1); b = float4(0, 1, 0, 1); }";
        using var target = Target(first)!;
        using var other = Target(second);
        using var buffer = depth.Length == 0 ? null : gpu.Gpu.CreateDepth(Size(depth).Width, Size(depth).Height);
        foreach (var isStencil in usesDepth ? (bool[])[false, true] : [false])
        {
            gpu.Gpu.Submit(context =>
            {
                context.SetTargets(buffer, target, other);
                context.Clear(ClearParts.All, new Vector4(0, 0, 1, 1), 1);
            });

            // The viewport is that of the first target, for the clear too.
            Assert.Equal(first, Area(target, 0xFF0000FF));
            if (other is not null)
            {
                Assert.Equal($"{Math.Min(target.Width, other.Width)}x{Math.Min(target.Height, other.Height)}", Area(other, 0xFF0000FF));
            }

            gpu.Gpu.Submit(context =>
            {
                context.SetTargets(buffer, target, other);
                gpu.Quad(context, second.Length == 0 ? GpuFixture.ColorPs : twoColours, new RenderStates { ZEnable = usesDepth && !isStencil, StencilEnable = isStencil }, z: 0.5f, color: new Vector4(1, 0, 0, 1));
            });
            Assert.Equal(firstArea, Area(target, 0xFFFF0000));
            Assert.Equal(secondArea, other is null ? "" : Area(other, 0xFF00FF00));
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>A clear of the depth alone, or together with the colour, reaches the part of the depth buffer in the viewport.</summary>
    [Theory]
    [InlineData("128x128", "64x64", ClearParts.Depth, "64x64")]
    [InlineData("128x32", "64x64", ClearParts.Depth | ClearParts.Target, "64x32")]
    [InlineData("64x64", "128x128", ClearParts.Depth, "64x64")]
    [InlineData("64x64", "128x128", ClearParts.Target, "0x0")]
    public void Clear_ReachesTheDepthInTheViewport(string target, string depth, ClearParts parts, string expected)
    {
        using var color = Target(target)!;
        using var buffer = gpu.Gpu.CreateDepth(Size(depth).Width, Size(depth).Height);
        using var whole = Target(depth)!;
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(buffer);
            context.Clear(ClearParts.Depth, default, 0.25f);
            context.SetTargets(buffer, color);
            context.Clear(parts, Vector4.One, 1);
            context.SetTargets(buffer, whole);
            context.Clear(ClearParts.Target, Vector4.Zero);
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates { ZWriteEnable = false }, z: 0.9f, color: new Vector4(1, 0, 0, 1));
        });
        Assert.Equal(expected, Area(whole, 0xFFFF0000));
        gpu.CheckDebugLayer();
    }

    public static TheoryData<string, bool, string> Pictures =>
        new MatrixTheoryData<string, bool, string>(["1280x720", "640x360"], [false, true], ["ZEnable = false;", "ZEnable = true;", "ZEnable = false; StencilEnable = true;"]);

    /// <summary>
    /// A post effect that draws to a texture larger than the picture, with the depth buffer of the screen. Whether it uses that
    /// or not, all of the texture is drawn, whatever the size of the picture.
    /// </summary>
    [Theory]
    [MemberData(nameof(Pictures))]
    public void LargeTexture_DoesNotDependOnThePicture(string picture, bool antialias, string states)
    {
        using var scene = new FxScene(gpu, Size(picture).Width, Size(picture).Height) { Antialias = antialias };
        scene.Add("a.pmx", Solid("0, 1, 0, 1"));
        scene.Add("post.x", Post("texture2D A : RENDERCOLORTARGET < int Width = 1024; int Height = 1024; >;",
            "RenderColorTarget0=A; RenderDepthStencilTarget=; Clear=Color; Clear=Depth; Pass=Fill;", states));
        for (var frame = 0; frame < 2; frame++)
        {
            Assert.Equal([Red, Red, Red], scene.Render(0.1f, 0.6f, 0.95f));
        }

        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>The depth test works in the part of the texture outside of the picture too.</summary>
    [Theory]
    [InlineData(1280, 720, false)]
    [InlineData(640, 360, false)]
    [InlineData(640, 360, true)]
    public void LargeTexture_IsTestedEverywhere(int width, int height, bool antialias)
    {
        using var scene = new FxScene(gpu, width, height) { Antialias = antialias };
        scene.Add("a.pmx", Solid("0, 1, 0, 1"));
        scene.Add("post.x", Post("texture2D A : RENDERCOLORTARGET < int Width = 1024; int Height = 1024; >;",
            "RenderColorTarget0=A; Clear=Color; ClearSetDepth=Zero; Clear=Depth; Pass=Fill;", "ZFunc = LESS;"));
        Assert.Equal([Blue, Blue, Blue], scene.Render(0.1f, 0.6f, 0.95f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>What an effect left in the depth buffer beside the picture must not reach into the next frame.</summary>
    [Fact]
    public void LargeTexture_StartsWithAnEmptyDepthBuffer()
    {
        using var scene = new FxScene(gpu);
        scene.Add("post.x", Post("texture2D A : RENDERCOLORTARGET < int Width = 64; int Height = 64; >;",
            "RenderColorTarget0=A; Clear=Color; Pass=Fill; ClearSetDepth=Zero; Clear=Depth;", "ZFunc = LESS;"));
        for (var frame = 0; frame < 3; frame++)
        {
            Assert.Equal([Red, Red], scene.Render(0.1f, 0.9f));
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>With targets of the effect alone the common area counts: the places are on the diagonal of the texture.</summary>
    [Theory]
    [InlineData("texture2D Z : RENDERDEPTHSTENCILTARGET < int Width = 4; int Height = 4; >;", "RenderDepthStencilTarget=Z;", "ZEnable = true;", Red, Blue)]
    [InlineData("texture2D Z : RENDERDEPTHSTENCILTARGET < int Width = 4; int Height = 4; >;", "RenderDepthStencilTarget=Z;", "ZEnable = false;", Red, Red)]
    [InlineData("texture2D B : RENDERCOLORTARGET < int Width = 4; int Height = 4; >;", "RenderColorTarget1=B;", "ZEnable = false;", Red, Blue)]
    [InlineData("texture2D B : RENDERCOLORTARGET < int Width = 16; int Height = 16; >;", "RenderColorTarget1=B;", "ZEnable = false;", Red, Red)]
    public void SmallerTargets_CutTheDrawing(string declaration, string script, string states, string inside, string outside)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("0, 1, 0, 1"));
        scene.Add("post.x", Post(declaration + "texture2D A : RENDERCOLORTARGET < int Width = 8; int Height = 8; >;",
            $"RenderColorTarget0=A; {script} Clear=Color; Clear=Depth; Pass=Fill;", states));
        Assert.Equal([inside, inside, outside, outside], scene.Render(0.1f, 0.4f, 0.6f, 0.9f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// ray-mmd marks its skin while the window is the target, with a depth buffer of its own. MMD's window has 8 samples and that
    /// has one, so nothing is marked there, as recorded in scene 3; with a texture as target it is.
    /// </summary>
    [Theory]
    [InlineData("", false, Blue)]
    [InlineData("", true, Blue)]
    [InlineData("B", false, Red)]
    public void OwnDepthBuffer_GetsNothingTogetherWithTheWindow(string target, bool antialias, string expected)
    {
        var script = "ScriptExternal=Color; ClearSetColor=Blue; ClearSetDepth=One; ClearSetStencil=Zero; RenderColorTarget0=A; Clear=Color; RenderDepthStencilTarget=Z; Clear=Depth; "
            + $"RenderColorTarget0={target}; Pass=Mark; RenderColorTarget0=A; Pass=Marked; RenderColorTarget0=; RenderDepthStencilTarget=; Pass=Show;";
        using var scene = new FxScene(gpu) { Antialias = antialias };
        scene.Add("post.x", $$"""
            {{PostHeader}}{{ScreenVs}}
            texture2D A : RENDERCOLORTARGET < float2 ViewPortRatio = {1, 1}; >;
            texture2D B : RENDERCOLORTARGET < float2 ViewPortRatio = {1, 1}; >;
            texture2D Z : RENDERDEPTHSTENCILTARGET < float2 ViewPortRatio = {1, 1}; string Format = "D24S8"; >;
            sampler S = sampler_state { texture = <A>; MinFilter = POINT; MagFilter = POINT; };
            float4 Blue = {0, 0, 1, 1}; float One = 1; float Zero = 0;
            float4 red() : COLOR0 { return float4(1, 0, 0, 1); }
            float4 show(float2 t : TEXCOORD0) : COLOR0 { return tex2D(S, t); }
            technique T < string Script = "{{script}}"; > {
              pass Mark < string Script = "Draw=Buffer;"; > { ZEnable = false; StencilEnable = true; StencilFunc = ALWAYS; StencilRef = 1; StencilPass = REPLACE; {{Pass("red()", "screen()")}} }
              pass Marked < string Script = "Draw=Buffer;"; > { ZEnable = false; StencilEnable = true; StencilFunc = EQUAL; StencilRef = 1; {{Pass("red()", "screen()")}} }
              pass Show < string Script = "Draw=Buffer;"; > { ZEnable = false; {{Pass("show()", "screen()")}} }
            }
            """);
        Assert.Equal([expected], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>In D3D9 only the second SetRenderTarget fails, and the slot stays empty.</summary>
    [Fact]
    public void SameTargetTwice_IsUsedOnce()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("0, 1, 0, 1"));
        scene.Add("post.x", Post("texture2D A : RENDERCOLORTARGET < int Width = 8; int Height = 8; >;", "RenderColorTarget0=A; RenderColorTarget1=A; Clear=Color; Pass=Fill;", ""));
        for (var frame = 0; frame < 2; frame++)
        {
            Assert.Equal([Red, Red], scene.Render(0.1f, 0.9f));
        }

        Assert.Contains("RenderColorTarget1", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>Two targets that change places are the same twice for a moment. That does no harm.</summary>
    [Fact]
    public void TargetsThatChangePlaces_AreBothUsed()
    {
        using var scene = new FxScene(gpu);
        scene.Add("post.x", Post("texture2D A : RENDERCOLORTARGET < int Width = 8; int Height = 8; >; texture2D B : RENDERCOLORTARGET < int Width = 8; int Height = 8; >;",
            "RenderColorTarget0=A; RenderColorTarget1=B; Clear=Color; RenderColorTarget0=B; RenderColorTarget1=A; Pass=Fill;", ""));
        Assert.Equal([Green], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>A post effect whose pass Fill draws red and, to a second target, green. In the end it shows the diagonal of A over blue.</summary>
    private static string Post(string declarations, string script, string states) => $$"""
        {{PostHeader}}{{ScreenVs}}{{declarations}}
        sampler S = sampler_state { texture = <A>; MinFilter = POINT; MagFilter = POINT; };
        float4 Blue = {0, 0, 1, 1}; float Zero = 0;
        void fill(out float4 a : COLOR0, out float4 b : COLOR1) { a = float4(1, 0, 0, 1); b = float4(0, 1, 0, 1); }
        float4 show(float2 t : TEXCOORD0) : COLOR0 { return tex2D(S, t.xx); }
        technique T < string Script = "ScriptExternal=Color; ClearSetColor=Blue; {{script}} RenderColorTarget0=; RenderColorTarget1=; RenderDepthStencilTarget=; Pass=Show;"; > {
          pass Fill < string Script = "Draw=Buffer;"; > { {{states}} {{Pass("fill()", "screen()")}} }
          pass Show < string Script = "Draw=Buffer;"; > { ZEnable = false; {{Pass("show()", "screen()")}} }
        }
        """;

    private GpuTexture? Target(string size) => size.Length == 0 ? null : gpu.Gpu.CreateTarget(Size(size).Width, Size(size).Height, D3D9Format.A8R8G8B8);

    private static (int Width, int Height) Size(string text) => (int.Parse(text.Split('x')[0]), int.Parse(text.Split('x')[1]));

    /// <summary>The size of the area of one colour (as ARGB) that starts at (0, 0).</summary>
    private string Area(GpuTexture target, uint color)
    {
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(gpu.Gpu.ReadBack(target)).ToArray();
        var places = Enumerable.Range(0, pixels.Length).Where(i => pixels[i] == color).ToArray();
        var (width, height) = places.Length == 0 ? (0, 0) : (places.Max(i => i % target.Width) + 1, places.Max(i => i / target.Width) + 1);
        Assert.Equal(width * height, places.Length);
        return $"{width}x{height}";
    }
}
