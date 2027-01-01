using System.Numerics;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;
using static FacetStage.Tests.FxScene;

namespace FacetStage.Tests;

/// <summary>
/// The item "エフェクトの1か所だけが失敗": whatever is wrong in an effect or its files costs only the object that has it,
/// and the user is told. The object a.pmx on the left has the fault, b.pmx on the right is always green.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FxFaultTests(GpuFixture gpu)
{
    private const string Red = "255 0 0";
    private const string Green = "0 255 0";

    /// <summary>What the standard drawing gives here.</summary>
    private const string Blue = "0 0 255";

    private static readonly string Good = Solid("1, 0, 0, 1");

    private static string Scripted(string declarations, string script, string states = "") => $$"""
        {{Vs}}{{declarations}}
        float4 ps() : COLOR0 { return float4(1, 0, 0, 1); }
        technique T < string Script = "{{script}} Pass=P;"; > { pass P { {{states}} {{Pass("ps()")}} } }
        """;

    /// <summary>Nothing can be made of these: the object is drawn in the standard way, with one warning.</summary>
    public static TheoryData<string, string> Unusable => new()
    {
        { "unknown format", "texture2D A : RENDERCOLORTARGET < string Format = \"NOTHING\"; >;" + Good },
        { "after good ones", "texture2D A : RENDERCOLORTARGET; texture2D B : RENDERDEPTHSTENCILTARGET; texture2D C : OFFSCREENRENDERTARGET; texture2D D : RENDERCOLORTARGET < string Format = \"NOTHING\"; >;" + Good },
        { "shared", "shared texture2D A : RENDERCOLORTARGET < string Format = \"NOTHING\"; >;" + Good },
        { "blend factor", Scripted("", "", "DestBlend = BOTHSRCALPHA;") },
    };

    [Theory]
    [MemberData(nameof(Unusable))]
    public void Unusable_FallsBack(string what, string effect)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", effect, right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        for (var frame = 0; frame < 2; frame++)
        {
            Assert.Equal([Blue, Green], scene.Render(0.4f, 0.75f));
        }

        var warning = Assert.Single(scene.Renderer.Warnings);
        Assert.True(warning.Contains("a.pmx") && warning.Contains("0.fx") && warning.Contains("標準の描画"), $"{what}: {warning}");
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// These are wrong as well, but the rest of the effect can be used. The third entry is what a warning has to name;
    /// empty for values MME takes without a word.
    /// </summary>
    public static TheoryData<string, string, string> Tolerable => new()
    {
        { "text as size", "texture2D A : RENDERCOLORTARGET < string Width = \"big\"; int Height = 4; >;" + Good, "Width" },
        { "texts as size", "texture2D A : RENDERCOLORTARGET < string Dimensions[2] = {\"a\", \"b\"}; >;" + Good, "Dimensions" },
        { "colour format for depth", "texture2D A : RENDERDEPTHSTENCILTARGET < string Format = \"A8R8G8B8\"; >;" + Good, "A8R8G8B8" },
        { "depth format for colour", "texture2D A : RENDERCOLORTARGET < string Format = \"D24S8\"; >;" + Good, "D24S8" },
        { "compressed format", "texture2D A : RENDERCOLORTARGET < string Format = \"DXT1\"; >;" + Good, "DXT1" },
        { "text as clear depth", "texture2D A : OFFSCREENRENDERTARGET < string ClearDepth = \"far\"; >;" + Good, "ClearDepth" },
        { "texts as clear colour", "texture2D A : OFFSCREENRENDERTARGET < string ClearColor[4] = {\"a\", \"b\", \"c\", \"d\"}; >;" + Good, "ClearColor" },
        { "too many levels", "texture2D A : RENDERCOLORTARGET < int Width = 4; int Height = 4; int Miplevels = 9; >;" + Good, "" },
        { "negative levels", "texture2D A : RENDERCOLORTARGET < int Width = 4; int Height = 4; int Levels = -1; >;" + Good, "" },
        { "too wide", "texture2D A : RENDERCOLORTARGET < int Width = 20000; int Height = 4; >;" + Good, "16384x4" },
        { "too large for the screen", "texture2D A : RENDERCOLORTARGET < float2 ViewportRatio = {1000, 1}; >;" + Good, "16384x16" },
        { "depth too wide", "texture2D A : RENDERDEPTHSTENCILTARGET < int2 Dimensions = {4, 20000}; >;" + Good, "4x16384" },
        { "zero", "texture2D A : RENDERCOLORTARGET < int Width = 0; int Height = 4; >;" + Good, "1x4" },
        { "negative", "texture2D A : RENDERCOLORTARGET < int2 Dimensions = {4, -4}; >;" + Good, "4x1" },
        { "negative ratio", "texture2D A : OFFSCREENRENDERTARGET < float2 ViewportRatio = {-1, 1}; >;" + Good, "1x16" },
        { "tiny ratio", "texture2D A : RENDERCOLORTARGET < float2 ViewportRatio = {0.001, 0.001}; >;" + Good, "" },
        { "text as switch", Good.Replace("Main {", "Main < string UseToon = \"1\"; > {"), "UseToon" },
        { "array as switch", Good.Replace("Main {", "Main < int UseTexture[2] = {1, 0}; > {"), "UseTexture" },
        { "number as pass", Good.Replace("Main {", "Main < int MMDPass = 1; > {"), "MMDPass" },
        { "array as subset", Good.Replace("Main {", "Main < int Subset[2] = {0, 1}; > {"), "Subset" },
        { "number as script", Good.Replace("Main {", "Main < int Script = 1; > {"), "Script" },
        { "clear depth too large", "texture2D A : OFFSCREENRENDERTARGET < float ClearDepth = 5; >;" + Good, "" },
        { "clear depth negative", "texture2D A : OFFSCREENRENDERTARGET < float ClearDepth = -1; >;" + Good, "" },
        { "short clear colour", "texture2D A : OFFSCREENRENDERTARGET < float3 ClearColor = {1, 1, 1}; >;" + Good, "" },
        { "file name of the default effect", "texture2D A : OFFSCREENRENDERTARGET < string DefaultEffect = \"b.pmx=x<|>?.fx;\"; >;" + Good, "b.pmx" },
        { "empty default effect", "texture2D A : OFFSCREENRENDERTARGET < string DefaultEffect = \"b.pmx=;\"; >;" + Good, "b.pmx" },
        { "number as default effect", "texture2D A : OFFSCREENRENDERTARGET < int DefaultEffect = 1; >;" + Good, "" },
        { "script clears with nonsense", Scripted("float D = 1e30; float S = -7; texture2D A : RENDERCOLORTARGET; texture2D Z : RENDERDEPTHSTENCILTARGET;",
            "RenderColorTarget0=A; RenderDepthStencilTarget=Z; ClearSetDepth=D; ClearSetStencil=S; ClearSetColor=A; Clear=Color; Clear=Depth; RenderColorTarget0=; RenderDepthStencilTarget=;"), "" },
        { "script names a depth buffer", Scripted("texture2D Z : RENDERDEPTHSTENCILTARGET;", "RenderColorTarget0=Z;"), "「Z」" },
        { "nonsense as states", Scripted("float N = 77; float F = 1e30;", "", "CullMode = (N); DepthBias = (F); SlopeScaleDepthBias = (F); StencilFunc = (N);").Replace("CullMode", "SrcBlend"), "" },
        { "missing texture", Textured("gone.png"), "gone.png" },
        { "folder as texture", Textured("."), "" },
        { "damaged texture", Textured("damaged.png"), "damaged.png" },
        { "damaged dds", Textured("damaged.dds"), "damaged.dds" },
        { "impossible texture name", Textured("a<|>?.png"), "a<|>?.png" },
        { "texture the GPU refuses", Textured("odd.dds"), "odd.dds" },
    };

    [Theory]
    [MemberData(nameof(Tolerable))]
    public void Tolerable_IsStillUsed(string what, string effect, string named)
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("damaged.png", "no picture");
        scene.Files.Write("damaged.dds", "DDS and nothing else");
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "odd.dds"), OddDds());
        scene.Add("a.pmx", effect, right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        for (var frame = 0; frame < 2; frame++)
        {
            Assert.Equal([Red, Green], scene.Render(0.4f, 0.75f));
        }

        if (named.Length > 0)
        {
            Assert.Contains(named, Assert.Single(scene.Renderer.Warnings));
        }
        else if (what != "folder as texture")
        {
            Assert.Empty(scene.Renderer.Warnings);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// More of what can be written wrongly. How the object itself looks is not the question here: the frame has to be drawn,
    /// with the other object in it, and D3D12 must have nothing to complain about.
    /// </summary>
    public static TheoryData<string, string> Odd => new()
    {
        { "huge array", Value("float4 A[70000];", "A[69999]") },
        { "large array", Value("float4 A[250];", "A[249]") },
        { "number as object name", Value("float3 V : CONTROLOBJECT < int name = 1; >;", "V.xyzz") },
        { "array as object name", Value("float3 V : CONTROLOBJECT < string name[2] = {\"a\", \"b\"}; >;", "V.xyzz") },
        { "number as item", Value("float3 V : CONTROLOBJECT < string name = \"b.pmx\"; int item = 1; >;", "V.xyzz") },
        { "matrix as item value", Value("float4x4 V : CONTROLOBJECT < string name = \"b.pmx\"; string item = \"X\"; >;", "V[0]") },
        { "number as matrix", Value("float V : WORLDVIEWPROJECTION;", "V") },
        { "matrix as number", Value("float4x4 V : TIME;", "V[0]") },
        { "matrix as size", Value("float4x4 V : VIEWPORTPIXELSIZE;", "V[0]") },
        { "array as colour", Value("float4 V[3] : DIFFUSE < string Object = \"Geometry\"; >;", "V[2]") },
        { "number as kind of object", Value("float4x4 V : WORLD < int Object = 3; >;", "V[0]") },
        { "unknown object", Value("float4x4 V : WORLD < string Object = \"Moon\"; >;", "V[0]") },
        { "unknown semantic", Value("float4 V : NOSUCHTHING;", "V") },
        { "text as sync", Value("float V : TIME < string SyncInEditMode = \"x\"; >;", "V") },
        { "number as script class", Value("float V : STANDARDSGLOBAL < int ScriptClass = 1; string ScriptOrder = \"x\"; > = 0.8;", "V") },
        { "values without texture", Value("texture2D N; float4 V[4] : TEXTUREVALUE < string TextureName = \"N\"; >;", "V[1]") },
        { "values of a missing name", Value("float4 V[4] : TEXTUREVALUE < string TextureName = \"Nothing\"; >;", "V[1]") },
        { "values without a name", Value("float4 V[4] : TEXTUREVALUE;", "V[1]") },
        { "values of a target", Value("texture2D N : RENDERCOLORTARGET < int Width = 9; int Height = 9; >; float4 V[4] : TEXTUREVALUE < string TextureName = \"N\"; >;", "V[1]") },
        { "texture without a name", Value("texture2D N < int ResourceName = 1; >; sampler S = sampler_state { texture = <N>; };", "tex2D(S, 0.5)") },
        { "wrong texture type", Value("textureCUBE N < string ResourceName = \"damaged.png\"; >; samplerCUBE S = sampler_state { texture = <N>; };", "texCUBE(S, 1)") },
        { "animated texture", Value("texture2D N : ANIMATEDTEXTURE < string ResourceName = \"damaged.png\"; string SeekVariable = \"x\"; float Offset = -1; >; sampler S = sampler_state { texture = <N>; };", "tex2D(S, 0.5)") },
        { "sampler of nothing", Value("sampler S = sampler_state { texture = <Nothing>; };", "tex2D(S, 0.5)") },
        { "sampler values", Value("texture2D N < string ResourceName = \"good.png\"; >; sampler S = sampler_state { texture = <N>; MaxAnisotropy = 1000; MinFilter = ANISOTROPIC; MipMapLodBias = 1e30; MaxMipLevel = 99; AddressU = 77; };", "tex2D(S, 0.5)") },
        { "state from 0/0", Scripted("float Z = 0;", "", "DepthBias = (Z / Z); SlopeScaleDepthBias = (Z / Z); AlphaRef = (Z / Z); StencilRef = (Z / Z);") },
        { "state from nothing", Scripted("", "", "DepthBias = (Nothing);") },
        { "constant from 0/0", Value("float Z = 0;", "float4(0 / Z, 1 / Z, sqrt(Z - 1), pow(Z - 2, 0.5))") },
        { "second target alone", Scripted("texture2D A : RENDERCOLORTARGET;", "RenderColorTarget1=A; Clear=Color; Pass=P; RenderColorTarget1=;") },
        { "target for nothing", Scripted("", "RenderColorTarget0=Nothing; Clear=Color;") },
        { "loop without end", Scripted("float N = 1e9;", "LoopByCount=N; Pass=P; LoopEnd=;") },
        { "loop over 0/0", Scripted("float N = 0;", "LoopByCount=N; LoopEnd=; LoopEnd=; LoopByCount=Nothing; Pass=P;") },
        { "script nonsense", Scripted("", "Clear=; =; Pass=; Pass=Nothing; ClearSetColor=Nothing; ;;; Draw=Moon;") },
        { "post effect of nothing", PostHeader + Good },
        { "include of nothing", "#include \"gone.fxh\"\n" + Good },
        { "include of itself", "#include \"0.fx\"\n" + Good },
        { "include with a null", "#include \"x\0y\"\n" + Good },
        { "include with an endless name", $"#include \"{new string('x', 40000)}\"\n" + Good },
        { "endless texture name", Textured(new string('x', 40000)) },
        { "endless effect name", $"texture2D A : OFFSCREENRENDERTARGET < string DefaultEffect = \"*={new string('x', 40000)}.fx;\"; >;" + Good },
        { "deep brackets in a state", Scripted("", "", $"DepthBias = {new string('(', 20000)}0{new string(')', 20000)};") },
        { "deep brackets in an annotation", $"texture2D A < int B = {new string('(', 20000)}0{new string(')', 20000)}; >;" + Good },
        { "deep brackets in a shader", Value("", new string('(', 20000) + "0" + new string(')', 20000)) },
        { "no pass", "technique T { }" },
        { "nothing at all", "" },
        { "only a brace", "{" },
        { "levels as text", "texture2D A : RENDERCOLORTARGET < string Miplevels = \"x\"; string AntiAlias = \"x\"; int Format = 21; >;" + Good },
        { "default effect without end", "texture2D A : OFFSCREENRENDERTARGET < string DefaultEffect = \"==;=;;*;self=\"; >;" + Good },
        { "default effect names itself", "texture2D A : OFFSCREENRENDERTARGET < string DefaultEffect = \"*=0.fx;\"; >;" + Good },
        { "default effect is a folder", "texture2D A : OFFSCREENRENDERTARGET < string DefaultEffect = \"*=.;\"; >;" + Good },
    };

    [Theory]
    [MemberData(nameof(Odd))]
    public void Odd_DoesNotStopTheFrame(string what, string effect)
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("damaged.png", "no picture");
        PngWriter.Save(Path.Combine(scene.Files.Folder, "good.png"), TestImages.Solid(2, 2, 0, 255, 0));
        scene.Add("a.pmx", effect, right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        for (var frame = 0; frame < 2; frame++)
        {
            var seen = scene.Render(0.4f, 0.75f);
            Assert.True(seen[1] == Green, $"{what}: {string.Join(", ", seen)}; {string.Join("\n", scene.Renderer.Warnings)}");
        }

        gpu.CheckDebugLayer();
    }

    private static string Value(string declarations, string value) => $$"""
        {{Vs}}{{declarations}}
        float4 ps() : COLOR0 { return float4(({{value}}).rgb * 0.5, 1); }
        technique T { pass P { {{Pass("ps()")}} } }
        """;

    private static string Textured(string file) => $$"""
        {{Vs}}
        texture2D N < string ResourceName = "{{file}}"; >; sampler S = sampler_state { texture = <N>; };
        float4 ps() : COLOR0 { return float4(1, tex2D(S, 0.5).gb, 1); }
        technique T { pass P { {{Pass("ps()")}} } }
        """;

    /// <summary>A name that cannot be a path at all, also not on Windows.</summary>
    [Fact]
    public void PathWithNull_IsWarnedOf()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Textured("x\0y.png"), right: 0);
        var b = scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        b.Effects = [.. b.Effects, new("main", "x\0y.fx", null)];
        Assert.Equal("0 0 255", scene.Render(0.75f)[0]);
        Assert.Contains(scene.Renderer.Warnings, warning => warning.Contains("b.pmx"));
        gpu.CheckDebugLayer();
    }

    /// <summary>Neither a post effect that draws the geometry nor anything else needs vertices to be there.</summary>
    [Theory]
    [InlineData("post", "")]
    [InlineData("body", "")]
    public void ModelWithoutVertices_DrawsNothing(string kind, string warning)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{(kind == "post" ? PostHeader : "")}}{{Vs}}
            float4 ps() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string Script = "{{(kind == "post" ? "ScriptExternal=Color; " : "")}}Pass=P;"; > { pass P { {{Pass("ps()")}} } }
            """, materials: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"));
        Assert.Equal([Green], scene.Render());
        Assert.Equal(warning, string.Concat(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>The same name for things of different kinds: MME shares only what agrees in its semantic too.</summary>
    [Fact]
    public void SharedNameOfDifferentKinds_IsNotShared()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", "shared texture2D M : RENDERDEPTHSTENCILTARGET < int Width = 4; int Height = 4; >;" + Good, right: 0);
        scene.Add("b.pmx", "shared texture2D M : OFFSCREENRENDERTARGET < int Width = 4; int Height = 4; >;" + Solid("0, 1, 0, 1"), left: 0);
        Assert.Equal([Red, Green], scene.Render(0.4f, 0.75f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>The format that cannot be made is that of the first one; the second one declares a possible one.</summary>
    [Fact]
    public void SharedTarget_BadDeclarationCostsOnlyItsOwnObject()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", "shared texture2D M : RENDERCOLORTARGET < string Format = \"NOTHING\"; int Width = 4; int Height = 4; >;" + Good, right: 0);
        scene.Add("b.pmx", $$"""
            {{Vs}}
            shared texture2D M : RENDERCOLORTARGET < int Width = 4; int Height = 4; >; sampler S = sampler_state { texture = <M>; };
            float4 One = {0, 1, 0, 1};
            float4 ps() : COLOR0 { return tex2D(S, 0.5); }
            technique T < string Script = "RenderColorTarget0=M; ClearSetColor=One; Clear=Color; RenderColorTarget0=; Pass=P;"; > { pass P { {{Pass("ps()")}} } }
            """, left: 0);
        Assert.Equal([Blue, Green], scene.Render(0.4f, 0.75f));
        Assert.Contains("a.pmx", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>The end of the GPU is not the fault of an effect: it must not look like one.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LostDevice_IsNoFaultOfTheEffect(bool isDrawnBefore)
    {
        using var scene = new FxScene(gpu);
        PngWriter.Save(Path.Combine(scene.Files.Folder, "t.png"), TestImages.Solid(2, 2, 0, 255, 0));
        scene.Add("a.pmx", "texture2D A : RENDERCOLORTARGET;" + Textured("t.png"));
        using var warp = Gpu.Create(false, true);
        using var renderer = new FrameRenderer(warp, scene.Files.Cache);
        if (isDrawnBefore)
        {
            renderer.Render(scene.Frame());

            // Windows' software renderer crashes when its device goes while it draws.
            warp.Flush();
        }

        using (var device = warp.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>())
        {
            device.RemoveDevice();
        }

        Assert.Equal(GpuProblem.DeviceLost, Assert.Throws<GpuException>(() => warp.ReadBack(renderer.Render(scene.Frame()))).Problem);
        Assert.Empty(renderer.Warnings);
    }

    /// <summary>What was made for an effect before it turned out to be unusable is released, and it is not tried again.</summary>
    [Fact]
    public void UnusableEffect_KeepsNoMemory()
    {
        const string large = "< int Width = 2048; int Height = 2048; >";
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $"texture2D A : RENDERCOLORTARGET {large}; texture2D B : RENDERCOLORTARGET {large}; texture2D C : RENDERCOLORTARGET {large}; texture2D D : RENDERCOLORTARGET < string Format = \"NOTHING\"; >;\n{Good}");
        scene.Render();
        var before = Memory();
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal([Blue], scene.Render());
        }

        // Once more what the three textures need would already be 48 MB.
        Assert.InRange(Memory() - before, long.MinValue, 40 << 20);
        gpu.CheckDebugLayer();
    }

    private static long Memory()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.PrivateMemorySize64;
    }

    /// <summary>A complete DDS file of 5x5 pixels, compressed; DX12 takes only multiples of 4.</summary>
    private static byte[] OddDds()
    {
        var file = new byte[128 + 32];
        foreach (var (at, value) in (ReadOnlySpan<(int, int)>)[(0, 0x20534444), (4, 124), (8, 0x1007), (12, 5), (16, 5), (76, 32), (80, 4), (84, 0x31545844), (108, 0x1000)])
        {
            BitConverter.TryWriteBytes(file.AsSpan(at), value);
        }

        return file;
    }
}
