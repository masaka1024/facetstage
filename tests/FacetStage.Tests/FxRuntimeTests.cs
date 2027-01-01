using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Scene;
using static FacetStage.Tests.FxScene;

namespace FacetStage.Tests;

/// <summary>Which technique is taken and what scripts mean; no GPU.</summary>
public sealed class FxSelectionTests : IDisposable
{
    private readonly FxFiles _files = new();

    public void Dispose() => _files.Dispose();

    private string? Select(string text, MmdPass pass = MmdPass.Object, int subset = 0, bool texture = false, bool sphere = false, bool toon = false) =>
        TechniqueSelector.Select(_files.Load(text), pass, subset, texture, sphere, toon)?.Name;

    [Theory]
    [InlineData("0-6,8", "0 1 2 3 4 5 6 8")]
    [InlineData("12-", "12 13 14")]
    [InlineData(" 1 , 3 - 4 ", "1 3 4")]
    public void Subset_Ranges(string subset, string expected)
    {
        var effect = _files.Load($"technique T < string Subset = \"{subset}\"; > {{ }}");
        var found = Enumerable.Range(0, 15).Where(i => TechniqueSelector.Select(effect, MmdPass.Object, i, false, false, false) is not null);
        Assert.Equal(expected, string.Join(' ', found));
    }

    [Fact]
    public void FirstMatchWins()
    {
        const string text = """
            technique Edge < string MMDPass = "edge"; > { }
            technique Textured < bool UseTexture = true; > { }
            technique Accessory < bool UseToon = false; bool UseSphereMap = true; > { }
            technique Any { }
            technique Late { }
            """;
        Assert.Equal("Any", Select(text));
        Assert.Equal("Textured", Select(text, texture: true, sphere: true));
        Assert.Equal("Accessory", Select(text, sphere: true));
        Assert.Equal("Any", Select(text, sphere: true, toon: true));
        Assert.Equal("Edge", Select(text, MmdPass.Edge));
        Assert.Null(Select(text, MmdPass.ObjectSs));
    }

    [Theory]
    [InlineData("Technique=B;", "B")]
    [InlineData("Technique=Technique?C:A;", "C")]
    public void Technique_OrderFromScript(string script, string expected) =>
        Assert.Equal(expected, Select($"float Script : STANDARDSGLOBAL < string Script = \"{script}\"; > = 0.8; technique A {{ }} technique B {{ }} technique C {{ }}"));

    [Fact]
    public void Script_Commands()
    {
        var commands = ScriptParser.Parse("RenderColorTarget0=A; rendercolortarget3 = B ;RenderColorTarget=;Clear=Depth; Pass=P;; RenderPort=x;");
        Assert.Equal(
            [
                (ScriptOp.RenderColorTarget, 0, "A"), (ScriptOp.RenderColorTarget, 3, "B"), (ScriptOp.RenderColorTarget, 0, ""),
                (ScriptOp.Clear, 0, "Depth"), (ScriptOp.Pass, 0, "P"), (ScriptOp.Unknown, 0, "RenderPort=x"),
            ],
            commands.Select(command => (command.Op, command.Index, command.Argument)));
    }

    [Theory]
    [InlineData("self=hide; Mirror*.x=a.fx; *=b.fx;", "Mirror1.X", true, "hide")]
    [InlineData("self=hide; Mirror*.x=a.fx; *=b.fx;", "Mirror1.X", false, "a.fx")]
    [InlineData("self=hide; Mirror*.x=a.fx; *=b.fx;", "miku.pmd", false, "b.fx")]
    [InlineData("sky?.*= ./Fog/a b.fx ;* = none;", "sky1.pmx", false, "./Fog/a b.fx")]
    [InlineData("sky?.*= ./Fog/a b.fx ;* = none;", "sky10.pmx", false, "none")]
    [InlineData("a.x=b.fx", "c.x", false, null)]
    public void DefaultEffect_OrderAndWildcards(string text, string file, bool isSelf, string? expected) =>
        Assert.Equal(expected, EffectAssigner.FindDefault(text, file, isSelf));
}

[Collection(GpuCollection.Name)]
public sealed class FxRuntimeTests(GpuFixture gpu)
{
    private const string Red = "255 0 0";
    private const string Green = "0 255 0";
    private const string Blue = "0 0 255";
    private const string Black = "0 0 0";
    private const string Yellow = "255 255 0";

    /// <summary>An effect that draws one float4 parameter.</summary>
    private static string Show(string declarations, string expression) => $$"""
        {{Vs}}{{declarations}}
        float4 ps() : COLOR0 { return float4({{expression}}); }
        technique T { pass P { {{Pass("ps()")}} } }
        """;

    /// <summary>A post effect that draws the scene into Scene, then with "code" what ends on the screen.</summary>
    private static string Post(string code, string script = "") => $$"""
        {{PostHeader}}{{ScreenVs}}
        float4 Zero = 0; float One = 1;
        texture2D Scene : RENDERCOLORTARGET;
        texture2D Depth : RENDERDEPTHSTENCILTARGET;
        sampler SceneSamp = sampler_state { texture = <Scene>; };
        float4 ps(float2 t : TEXCOORD0) : COLOR0 { float4 c = tex2D(SceneSamp, t); {{code}} }
        technique T < string Script = "RenderColorTarget0=Scene; RenderDepthStencilTarget=Depth; ClearSetColor=Zero; ClearSetDepth=One; Clear=Color; Clear=Depth; ScriptExternal=Color; RenderColorTarget0=; RenderDepthStencilTarget=; {{script}} Pass=P;"; >
        { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; AlphaTestEnable = false; {{Pass("ps()", "screen()")}} } }
        """;

    /// <summary>For the item "中身が空のテクニック" as well: nothing is drawn, not even in the standard way.</summary>
    [Fact]
    public void EmptyTechnique_DrawsNothing()
    {
        using var scene = new FxScene(gpu) { Background = Vector3.UnitY };
        scene.Add("a.pmx", "technique T { }");
        Assert.Equal([Green], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        Assert.Empty(scene.Renderer.Log.Draws);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void NoMatchingTechnique_UsesStandard()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("1, 0, 0, 1").Replace("technique Main ", "technique Main < string Subset = \"1\"; > "), materials: 2);
        Assert.Equal([Blue, Red], scene.Render(0.25f, 0.75f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    public static TheoryData<bool, string, string> Taken =>
        new MatrixTheoryData<bool, string, string>([false, true], ["clip(t.x - 0.5);", "c.a = t.x > 0.5;"], ["ZFunc = LESS;", "ZFunc = ALWAYS; StencilFunc = NOTEQUAL; StencilRef = 1;"]);

    /// <summary>What clip or the alpha test takes away leaves nothing: no colour, no depth and no stencil, with and without samples. The second pass is only seen where the first one is not.</summary>
    [Theory]
    [MemberData(nameof(Taken))]
    public void PixelsTakenAway_LeaveNoDepthAndNoStencil(
        bool antialias, string code, string where)
    {
        using var scene = new FxScene(gpu) { Antialias = antialias };
        scene.Add("a.pmx", $$"""
            void vs(float4 p : POSITION, out float4 o : POSITION, out float2 t : TEXCOORD0) { o = p; t = p.xy * 0.5 + 0.5; }
            float4 first(float2 t : TEXCOORD0) : COLOR0 { float4 c = float4(1, 0, 0, 1); {{code}} return c; }
            float4 second() : COLOR0 { return float4(0, 1, 0, 1); }
            technique T {
              pass P1 { AlphaBlendEnable = false; {{Pass("first()")}} }
              pass P2 { AlphaBlendEnable = false; {{where}} {{Pass("second()")}} }
            }
            """);
        Assert.Equal([Green, Red], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Script_KeepsTargetsUntilChanged()
    {
        // P1 draws to A. Without a new command P2 does as well; the last pass, back on the screen, shows A.
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}{{ScreenVs}}
            texture2D A : RENDERCOLORTARGET;
            sampler S = sampler_state { texture = <A>; };
            float4 color(uniform float4 c) : COLOR0 { return c; }
            float4 show(float2 t : TEXCOORD0) : COLOR0 { return float4(tex2D(S, t).rgb, 1); }
            technique T < string Script = "Pass=P1; Pass=P2; RenderColorTarget0=; Pass=P3;"; > {
              pass P1 < string Script = "RenderColorTarget0=A; Draw=Geometry;"; > { {{Pass("color(float4(1, 0, 0, 1))")}} }
              pass P2 { AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; {{Pass("color(float4(0, 1, 0, 1))")}} }
              pass P3 < string Script = "Draw=Buffer;"; > { ZEnable = false; {{Pass("show()", "screen()")}} }
            }
            """);

        // The next object starts on the screen again.
        scene.Add("b.pmx", Solid("0, 0, 1, 1"), left: 0, z: 0);
        Assert.Equal([Yellow, Blue], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Script_FourTargets()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}{{ScreenVs}}
            texture2D A : RENDERCOLORTARGET; texture2D B : RENDERCOLORTARGET; texture2D C : RENDERCOLORTARGET; texture2D D : RENDERCOLORTARGET;
            sampler SA = sampler_state { texture = <A>; }; sampler SB = sampler_state { texture = <B>; };
            sampler SC = sampler_state { texture = <C>; }; sampler SD = sampler_state { texture = <D>; };
            struct Four { float4 a : COLOR0; float4 b : COLOR1; float4 c : COLOR2; float4 d : COLOR3; };
            Four four(uniform float v) { Four o; o.a = o.b = o.c = o.d = float4(v, v, v, 1); return o; }
            float4 show(float2 t : TEXCOORD0) : COLOR0 { return float4(tex2D(SA, t).r, tex2D(SB, t).r, tex2D(SC, t).r * 0.5 + tex2D(SD, t).r * 0.25, 1); }
            technique T < string Script = "RenderColorTarget0=A; RenderColorTarget1=B; RenderColorTarget2=C; RenderColorTarget3=D; Pass=One; RenderColorTarget1=; Pass=Zero; RenderColorTarget0=; RenderColorTarget2=; RenderColorTarget3=; Pass=Show;"; > {
              pass One { AlphaBlendEnable = false; {{Pass("four(1)")}} }
              pass Zero { AlphaBlendEnable = false; {{Pass("four(0)")}} }
              pass Show < string Script = "Draw=Buffer;"; > { ZEnable = false; {{Pass("show()", "screen()")}} }
            }
            """);

        // Only B was taken off before the second pass, so only it keeps the 1 of the first.
        Assert.Equal([Green], scene.Render());
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void SharedTexture_AcrossTwoEffects()
    {
        using var scene = new FxScene(gpu);

        // The first one names the texture only; size and format come from the second.
        scene.Add("a.pmx", $$"""
            {{Vs}}
            shared texture2D Common : RENDERCOLORTARGET;
            float4 ps() : COLOR0 { return float4(4, 0, 0, 1); }
            technique T < string Script = "RenderColorTarget0=Common; Pass=P;"; > { pass P { ZEnable = false; {{Pass("ps()")}} } }
            """);
        scene.Add("b.pmx", $$"""
            {{Vs}}
            shared texture2D Common : RENDERCOLORTARGET < int Width = 8; int Height = 4; string Format = "A16B16G16R16F"; >;
            sampler S = sampler_state { texture = <Common>; };
            float4 ps() : COLOR0 { return float4(0, tex2D(S, 0.5).r == 4, 0, 1); }
            technique T { pass P { {{Pass("ps()")}} } }
            """);
        Assert.Equal([Green], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        var target = scene.Renderer.Log.Draws.First().Targets[0]!;
        Assert.Equal((8, 4, D3D9Format.A16B16G16R16F), (target.Width, target.Height, target.Format));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void SharedTexture_DifferentDeclarationsWarn()
    {
        using var scene = new FxScene(gpu);
        foreach (var size in (int[])[8, 16, 8])
        {
            scene.Add($"{size}.pmx", $"shared texture2D Common : RENDERCOLORTARGET < int Width = {size}; int Height = 4; >;\n{Solid("1, 0, 0, 1")}");
        }

        scene.Render();
        Assert.Contains("Common", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>The effect with the annotations decides, and the file lies beside that one, whichever is read first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedTexture_FromFile(bool isDeclaredFirst)
    {
        using var scene = new FxScene(gpu);
        Directory.CreateDirectory(Path.Combine(scene.Files.Folder, "sub"));
        PngWriter.Save(Path.Combine(scene.Files.Folder, "sub", "g.png"), TestImages.Solid(2, 2, 0, 255, 0));
        var owner = "shared texture2D N < string ResourceName = \"g.png\"; >;\n" + Solid("1, 0, 0, 1");
        const string reader = "shared texture2D N; sampler S = sampler_state { texture = <N>; };";
        var (a, b) = (scene.Add("a.pmx", right: 0), scene.Add("b.pmx", left: 0));
        scene.Assign(isDeclaredFirst ? a : b, "main", "sub/owner.fx", owner);
        scene.Assign(isDeclaredFirst ? b : a, "main", "reader.fx", Show(reader, "tex2D(S, 0.5)"));
        Assert.Equal(isDeclaredFirst ? [Red, Green] : [Green, Red], scene.Render(0.4f, 0.75f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData("shared texture2D N;", 1)]
    [InlineData("shared texture2D N < string ResourceName = \"b.png\"; >;", 0)]
    [InlineData("texture2D N < string ResourceName = \"b.png\"; >;", 0)]
    public void SharedTexture_FromFileWarnings(string declaration, int missing)
    {
        using var scene = new FxScene(gpu);
        foreach (var name in (string[])["a.png", "b.png"])
        {
            PngWriter.Save(Path.Combine(scene.Files.Folder, name), TestImages.Solid(2, 2, 0, 255, 0));
        }

        const string show = " sampler S = sampler_state { texture = <N>; };";
        scene.Add("a.pmx", Show(declaration + show, "tex2D(S, 0.5)"), right: 0);
        scene.Render();
        Assert.Equal(missing, scene.Renderer.Warnings.Count);
        Assert.All(scene.Renderer.Warnings, warning => Assert.Contains("「N」", warning));

        // Another file under the same shared name.
        scene.Add("b.pmx", Show("shared texture2D N < string ResourceName = \"a.png\"; >;" + show, "tex2D(S, 0.5)"), left: 0);
        Assert.Equal([Green, Green], scene.Render(0.4f, 0.75f));
        Assert.Equal(declaration.StartsWith("shared", StringComparison.Ordinal) && missing == 0 ? 1 : missing, scene.Renderer.Warnings.Count);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Two objects with the same mirror. Whichever is there draws it: then "self" and (OffscreenOwner) mean that one.
    /// </summary>
    [Fact]
    public void SharedOffscreen_DrawnByWhoeverIsThere()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("owner.fx", $$"""
            {{Vs}} float3 Place : CONTROLOBJECT < string name = "(OffscreenOwner)"; >;
            float4 ps() : COLOR0 { return float4(0, Place.y, 0, 1); }
            technique T { pass P { ZEnable = false; {{Pass("ps()")}} } }
            """);
        var mirror = Mirror("self=hide; m?.x=owner.fx; *=hide;").Replace("texture2D Mirror", "shared texture2D Mirror");
        var first = scene.Add("m1.x", mirror, right: 0, height: 1);
        var second = scene.Add("m2.x", mirror, left: 0, height: 0.4f);

        // The first one draws: the second is seen in it.
        Assert.Equal([Green, Green], scene.Render(0.4f, 0.75f));
        first.Visible = false;
        Assert.Equal([Black, Blue], scene.Render(0.4f, 0.75f));

        var third = scene.Add("m3.x", "technique OnlyInTheMirror { }");
        Assert.Equal([Black, "0 102 0"], scene.Render(0.4f, 0.75f));
        first.Visible = true;
        second.Visible = false;
        Assert.Equal([Green, Black], scene.Render(0.4f, 0.75f));
        third.Visible = false;
        Assert.Equal([Blue, Black], scene.Render(0.4f, 0.75f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>The same when the first one cannot be used, whether that shows at once or only while drawing.</summary>
    [Theory]
    [InlineData("return nothing;", "")]
    [InlineData("return 1;", "RenderColorTarget0=Two; RenderColorTarget1=Eight;")]
    public void SharedOffscreen_FirstDeclarerIsBroken(string code, string script)
    {
        using var scene = new FxScene(gpu);
        const string declaration = "shared texture2D M : OFFSCREENRENDERTARGET < int Width = 4; int Height = 4; float4 ClearColor = {0, 1, 0, 1}; string DefaultEffect = \"*=hide;\"; >;";
        scene.Add("a.pmx", $$"""
            {{Vs}}{{declaration}}
            texture2D Two : RENDERCOLORTARGET < bool AntiAlias = true; >; texture2D Eight : RENDERCOLORTARGET;
            float4 ps() : COLOR0 { {{code}} }
            technique T < string Script = "{{script}} Pass=P;"; > { pass P { {{Pass("ps()")}} } }
            """, right: 0);
        scene.Add("b.pmx", Show(declaration + " sampler S = sampler_state { texture = <M>; };", "tex2D(S, 0.5)"), left: 0);
        Assert.Equal([Blue, Green], scene.Render(0.4f, 0.75f));
        Assert.Contains("a.pmx", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>What an effect keeps from frame to frame in a shared texture stays when another object draws the mirror.</summary>
    [Fact]
    public void SharedOffscreen_ChangeOfOwnerKeepsContents()
    {
        using var scene = new FxScene(gpu);
        const string mirror = "shared texture2D M : OFFSCREENRENDERTARGET < int Width = 4; int Height = 4; string DefaultEffect = \"*=hide;\"; >;";
        var first = scene.Add("a.pmx", mirror + Solid("0, 0, 0, 1"), left: -4, right: -3);
        scene.Add("b.pmx", $$"""
            {{Vs}}{{mirror}}
            shared texture2D Sum : RENDERCOLORTARGET < int Width = 1; int Height = 1; string Format = "R32F"; >;
            sampler S = sampler_state { texture = <Sum>; };
            float4 add() : COLOR0 { return 1; }
            float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r / 5, 0, 0, 1); }
            technique T < string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
              pass Add { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; {{Pass("add()")}} }
              pass Show { ZEnable = false; {{Pass("show()")}} }
            }
            """);
        Assert.Equal(["51 0 0"], scene.Render());
        first.Visible = false;
        Assert.Equal(["102 0 0"], scene.Render());
        first.Visible = true;
        Assert.Equal(["153 0 0"], scene.Render());
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData("float v", "gone.x", "", "v / 10, 0, 0, 1", Red)]
    [InlineData("float v", "gone.pmd", "", "v, 0, 0, 1", Red)]
    [InlineData("float v", "gone.pmd", "まばたき", "v, 1, 0, 1", Green)]
    [InlineData("float v", "gone.x", "Tr", "v, 1, 0, 1", Green)]
    [InlineData("float3 v", "gone.x", "", "v, 1", Black)]
    [InlineData("float4 v", "gone.pmx", "センター", "v.w, v.xyz", Red)]
    [InlineData("float4x4 v", "gone.x", "", "v._11 == 10, v._44 == 1, v._12, 1", Yellow)]
    [InlineData("float4x4 v", "gone.pmd", "センター", "v._11 == 1, v._44 == 1, v._12, 1", Yellow)]
    [InlineData("bool v", "gone.x", "", "v, 1, 0, 1", Green)]
    public void ControlObject_MissingObjectDefaults(string declaration, string name, string item, string expression, string expected)
    {
        using var scene = new FxScene(gpu);
        var control = $"{declaration} : CONTROLOBJECT < string name = \"{name}\"; {(item.Length > 0 ? $"string item = \"{item}\";" : "")} >;";
        scene.Add("a.pmx", Show(control, expression.Replace("v.w, v.xyz", "v.w, v.xy, 1")));
        Assert.Equal([expected], scene.Render());
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ControlObject_BoneAndMorph()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Show("""
            float3 bone : CONTROLOBJECT < string name = "Ctrl.pmx"; string item = "先"; >;
            float morph : CONTROLOBJECT < string name = "ctrl.PMX"; string item = "強さ"; >;
            bool visible : CONTROLOBJECT < string name = "ctrl.pmx"; >;
            float size : CONTROLOBJECT < string name = "(self)"; >;
            """, "bone.x == 3 && bone.y == 4 && bone.z == 5, morph, visible && size == 1 ? 0 : 1, 1"));
        var control = scene.Add("ctrl.pmx", "technique T { }", change: model =>
        {
            model.Bones = [BoneModels.Bone("元", default), BoneModels.Bone("先", new(1, 1, 1))];
            model.Morphs = [new Morph { Name = "強さ" }];
        });
        control.Pose.Moves[1] = new Vector3(2, 3, 4);
        control.Pose.Morphs[0] = 0.2f;
        control.Pose.SolveAll();
        Assert.Equal(["255 51 0"], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>The nearest one drawn before counts, otherwise the last one.</summary>
    [Theory]
    [InlineData(1, "0.2")]
    [InlineData(3, "0.6")]
    [InlineData(0, "0.8")]
    public void ControlObject_SameNameTwice(int reader, string expected)
    {
        using var scene = new FxScene(gpu);
        for (var i = 0; i < 5; i++)
        {
            if (i == reader)
            {
                scene.Add("a.pmx", Show("float m : CONTROLOBJECT < string name = \"c.pmx\"; string item = \"m\"; >;", "m, 0, 0, 1"));
                continue;
            }

            var control = scene.Add("c.pmx", "technique T { }", change: model => model.Morphs = [new Morph { Name = "m" }]);
            control.Pose.Morphs[0] = new[] { 0.2f, 0.4f, 0.6f, 0.5f, 0.8f }[i];
        }

        // Before the reader at 1 is only 0, before the one at 3 the nearest is 2, before the one at 0 none.
        Assert.Equal([$"{(int)(float.Parse(expected) * 255 + 0.5f)} 0 0"], scene.Render());
        gpu.CheckDebugLayer();
    }

    private static string Mirror(string defaults, string size = "int Width = 8; int Height = 8;") => $$"""
        {{Vs}}
        texture2D Mirror : OFFSCREENRENDERTARGET < {{size}} float4 ClearColor = { 0, 0, 1, 1 }; string DefaultEffect = "{{defaults}}"; >;
        sampler S = sampler_state { texture = <Mirror>; MINFILTER = POINT; MAGFILTER = POINT; };
        float4 ps() : COLOR0 { return float4(tex2D(S, 0.5).rgb, 1); }
        technique T { pass P { {{Pass("ps()")}} } }
        """;

    [Fact]
    public void Offscreen_ExcludesSelfWhenHidden()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("green.fx", Solid("0, 1, 0, 1"));
        scene.Add("mirror.x", Mirror("self=hide; *=green.fx;"), left: 0, z: 0);
        Assert.Equal([Black, Blue], scene.Render(0.25f, 0.75f));

        scene.Add("a.pmx", Solid("1, 0, 0, 1"));
        Assert.Equal([Red, Green], scene.Render(0.25f, 0.75f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Offscreen_SceneFileWinsAndNoneIsStandard()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("green.fx", Solid("0, 1, 0, 1"));
        scene.Add("mirror.x", Mirror("self=hide; *=none;"), left: 0, z: 0);
        var a = scene.Add("a.pmx", Solid("1, 0, 0, 1"));
        a.Materials[0].Diffuse = new Vector4(1, 1, 0, 1);
        Assert.Equal([Yellow], scene.Render(0.75f));

        scene.Assign(a, "Mirror", "own.fx", Solid("0, 1, 0, 1"));
        Assert.Equal([Green], scene.Render(0.75f));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// An effect in the .emm does not show what "DefaultEffect" hides, "show = true" does: MMD left the floor of alicia_ray out of all maps of ray-mmd that hide "*.x" by themselves.
    /// </summary>
    [Theory]
    [InlineData("*.x=hide; *=none;", "Acs1 = own.fx", Blue)]
    [InlineData("*.x=hide; *=none;", "Acs1[0] = own.fx", Blue)]
    [InlineData("*.x=hide; *=none;", "Acs1 = own.fx\nAcs1.show = true", Green)]
    [InlineData("*.x=none; *=hide;", "Acs1 = own.fx", Green)]
    public void Offscreen_EffectOfTheEmmDoesNotShowWhatIsHidden(string defaults, string lines, string expected)
    {
        using var scene = new FxScene(gpu);
        scene.Add("mirror.pmx", Mirror("self=hide; " + defaults), left: 0, z: 0);
        var floor = scene.Add("floor.x", Solid("1, 0, 0, 1"));
        var emm = EmmReader.Read(new MemoryStream(Encoding.ASCII.GetBytes($"[Info]\nVersion = 3\n[Object]\nAcs1 = floor.x\nPmd2 = mirror.pmx\n[Effect@Mirror]\nOwner = Pmd2\n{lines}\n")));
        var item = new ProjectObject(true, 0);
        var files = new Dictionary<string, string> { ["own.fx"] = scene.Files.Write("own.fx", Solid("0, 1, 0, 1")) };
        floor.Effects = [.. floor.Effects, .. ProjectEffects.Of(emm, new Dictionary<string, ProjectObject> { ["Acs1"] = item }, files)[item]];
        Assert.Equal([Red, expected], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    /// <summary>Green where "Map" shows what the model beside it has there, black where nothing was drawn into it.</summary>
    private static string Nested(string defaults, string semantic = "OFFSCREENRENDERTARGET", string kind = "texture2D") => $$"""
        {{Vs}}
        {{kind}} Map : {{semantic}} < int Width = 4; int Height = 4; float4 ClearColor = { 1, 0, 0, 1 }; string DefaultEffect = "{{defaults}}"; >;
        sampler S = sampler_state { texture = <Map>; };
        float4 ps() : COLOR0 { return float4(tex2D(S, 0.5).rgb, 1); }
        technique T { pass P { {{Pass("ps()")}} } }
        """;

    /// <summary>
    /// An effect that is used only within an offscreen target can have one of its own, as the lights of ray-mmd with their shadows: it is drawn too, before the one that reads it, with
    /// what its "DefaultEffect" says. In MMD the lights of b_light_2 shine, which they do not with an empty map of shadows.
    /// </summary>
    [Fact]
    public void Offscreen_WithinAnother_IsDrawnFirst()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("green.fx", Solid("0, 1, 0, 1"));
        scene.Files.Write("nested.fx", Nested("self=hide; *.x=hide; *.pmd=green.fx; *=none;"));
        scene.Add("mirror.x", Mirror("self=hide; *.pmx=nested.fx; *=hide;"), left: 0, z: 0);
        scene.Add("light.pmx", Solid("0, 0, 0, 1"));
        Assert.Equal([Red], scene.Render(0.75f));

        var box = scene.Add("box.pmd", Solid("0, 0, 0, 1"));
        Assert.Equal([Green], scene.Render(0.75f));
        Assert.Equal([4, 8, 32, 32, 32], scene.Renderer.Log.Draws.Select(draw => draw.Targets[0]!.Width));
        Assert.Empty(scene.Renderer.Warnings);

        // Nobody draws it any more than what nobody sees.
        scene.Objects[1].Visible = false;
        scene.Render();
        Assert.Equal([32, 32], scene.Renderer.Log.Draws.Select(draw => draw.Targets[0]!.Width));
        gpu.CheckDebugLayer();
    }

    /// <summary>Within one within another, and one that names itself: there it sees what is in it so far, which is the colour of the clearing.</summary>
    [Fact]
    public void Offscreen_WithinItself_Ends()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("green.fx", Solid("0, 1, 0, 1"));
        scene.Files.Write("inner.fx", Nested("*.pmd=green.fx; *=hide;"));
        scene.Files.Write("outer.fx", Nested("*.pmx=inner.fx; *=hide;"));
        scene.Add("mirror.x", Mirror("*.pmx=outer.fx; *=hide;"), left: 0, z: 0);
        scene.Add("light.pmx", Solid("0, 0, 0, 1"));
        scene.Add("box.pmd", Solid("0, 0, 0, 1"));
        Assert.Equal([Green], scene.Render(0.75f));

        scene.Files.Write("self.fx", Nested("*.pmx=self.fx; *=hide;"));
        scene.Assign(scene.Objects[1], "Mirror", "self.fx", Nested("*.pmx=self.fx; *=hide;"));
        Assert.Equal([Red], scene.Render(0.75f));
        Assert.Equal([4, 8, 32, 32, 32], scene.Renderer.Log.Draws.Select(draw => draw.Targets[0]!.Width));
        gpu.CheckDebugLayer();
    }

    /// <summary>What the .emm says of it stands in the tab whose owner names the tab around it. The one of the same name on the main screen has nothing to do with it (assign: MapA and MapA(1)).</summary>
    [Theory]
    [InlineData("Acs1", "Acs1@Mirror", Red, Yellow)]
    [InlineData("Acs1@Mirror", "Acs1", Yellow, Red)]
    [InlineData("Acs1@Other", "Acs1", Yellow, Green)]
    public void Offscreen_WithinAnother_HasItsOwnTab(string first, string second, string main, string nested)
    {
        // The light shows its Map on the left itself, and on the right in the mirror; there with another effect, so that it is another Map.
        using var scene = new FxScene(gpu);
        scene.Files.Write("green.fx", Solid("0, 1, 0, 1"));
        scene.Files.Write("nested.fx", Nested("*.pmd=green.fx; *=hide;"));
        scene.Add("light.x", Nested("*.pmd=green.fx; *=hide;"), right: 0.3f, z: 0);
        scene.Add("mirror.x", Mirror("light.x=nested.fx; *=hide;"), left: 0, z: 0);
        var box = scene.Add("box.pmd", Solid("0, 0, 0, 1"), z: 0.9f);
        scene.Assign(box, "Map", "red.fx", Solid("1, 0, 0, 1"));
        scene.Assign(box, "Map(1)", "yellow.fx", Solid("1, 1, 0, 1"));
        scene.Objects[0].EffectId = "Acs1";
        scene.Objects[1].EffectId = "Acs2";
        scene.Tabs = [new EffectTab("Mirror", "Acs2"), new EffectTab("Map", first), new EffectTab("Map(1)", second)];
        Assert.Equal([main, nested], scene.Render(0.25f, 0.75f));

        // The window shows tabs only of the main screen, and what is saved comes from there.
        Assert.Equal(["Map" + (first == "Acs1" ? "" : "(1)"), "Mirror"], scene.Renderer.EffectsByThemselves!.Targets.Select(target => target.Name));
        gpu.CheckDebugLayer();
    }

    /// <summary>The size of the offscreen target, or of the screen, whatever RenderColorTarget says.</summary>
    [Fact]
    public void ViewportPixelSize_IsThatOfTheScreen()
    {
        const string size = """
            float2 Size : VIEWPORTPIXELSIZE;
            texture2D Small : RENDERCOLORTARGET < int Width = 4; int Height = 4; >;
            sampler SmallSamp = sampler_state { texture = <Small>; };
            float4 size() : COLOR0 { return float4(Size / 64, 0, 1); }
            float4 ps() : COLOR0 { return float4(tex2D(SmallSamp, 0.5).rgb, 1); }
            technique T < string Script = "RenderColorTarget0=Small; Pass=A; RenderColorTarget0=; Pass=B;"; > { pass A { ZEnable = false;
            """;
        var text = $"{Vs}{size} {Pass("size()")} }} pass B {{ {Pass("ps()")} }} }}";
        using var scene = new FxScene(gpu);
        scene.Files.Write("size.fx", text);
        scene.Add("mirror.x", Mirror("self=hide; *=size.fx;", "int2 Dimensions = { 64, 32 };"), left: 0, z: 0);
        scene.Add("a.pmx", text);
        Assert.Equal(["128 64 0", "255 128 0"], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Offscreen_ReversedOrderOfDeclaration()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("any.fx", Solid("0, 1, 0, 1"));
        scene.Add("a.x", $$"""
            texture2D A : OFFSCREENRENDERTARGET < int Width = 1; int Height = 1; string DefaultEffect = "*=any.fx"; >;
            texture2D B : OFFSCREENRENDERTARGET < int Width = 2; int Height = 2; string DefaultEffect = "*=any.fx"; >;
            texture2D C : OFFSCREENRENDERTARGET < int Width = 3; int Height = 3; string DefaultEffect = "*=any.fx"; >;
            {{Solid("1, 0, 0, 1")}}
            """);
        scene.Render();
        Assert.Equal([3, 2, 1, 32], scene.Renderer.Log.Draws.Select(draw => draw.Targets[0]!.Width));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ReadingOwnTarget_UsesPreviousContents()
    {
        // A starts with 0.25; the second pass reads it while drawing to it and doubles it.
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}{{ScreenVs}}
            float4 Quarter = { 0.25, 0.25, 0.25, 1 };
            texture2D A : RENDERCOLORTARGET < string Format = "A32B32G32R32F"; >;
            sampler S = sampler_state { texture = <A>; };
            float4 twice(float2 t : TEXCOORD0) : COLOR0 { return tex2D(S, t) * 2; }
            float4 show(float2 t : TEXCOORD0) : COLOR0 { return float4(tex2D(S, t).r == 0.5, tex2D(S, t).r == 0.25, 0, 1); }
            technique T < string Script = "RenderColorTarget0=A; ClearSetColor=Quarter; Clear=Color; Pass=P1; RenderColorTarget0=; Pass=P2;"; > {
              pass P1 < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; {{Pass("twice()", "screen()")}} }
              pass P2 < string Script = "Draw=Buffer;"; > { ZEnable = false; {{Pass("show()", "screen()")}} }
            }
            """);
        Assert.Equal([Red], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>For the item "エフェクトの1か所だけが失敗" as well.</summary>
    [Theory]
    [InlineData("syntax", "float4 ps( : COLOR0 {")]
    [InlineData("shader", "technique T { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } } float4 vs(float4 p : POSITION) : POSITION { return p; } float4 ps() : COLOR0 { return nothing; }")]
    [InlineData("format", "texture2D A : RENDERCOLORTARGET < string Format = \"Q8\"; >;")]
    public void BrokenEffect_OnlyThatObjectFallsBack(string kind, string text)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", kind == "format" ? text + Solid("1, 0, 0, 1") : text, right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        Assert.Equal([Blue, Green], scene.Render(0.4f, 0.75f));
        Assert.Equal([Blue, Green], scene.Render(0.4f, 0.75f));
        var warning = Assert.Single(scene.Renderer.Warnings);
        Assert.Contains("a.pmx", warning);
        Assert.Contains("0.fx", warning);
        Assert.Contains("標準の描画", warning);
        gpu.CheckDebugLayer();
    }

    /// <summary>One that only fails while drawing: nothing it drew before stays.</summary>
    [Fact]
    public void BrokenWhileDrawing_FallsBackWithoutRemains()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}
            texture2D A : RENDERCOLORTARGET < bool AntiAlias = true; >; texture2D B : RENDERCOLORTARGET;
            float4 ps() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string Script = "Pass=P; RenderColorTarget0=Scenes; RenderColorTarget1=B; Clear=Color; Pass=P;"; > { pass P { ZWriteEnable = false; {{Pass("ps()")}} } }
            technique Unused < string Subset = "9"; > { }
            """.Replace("Scenes", "A"), right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        Assert.Equal([Blue, Green], scene.Render(0.4f, 0.75f));
        Assert.Contains("標準の描画", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void TwoPostEffects_Nest()
    {
        // The effect loaded last starts first and so ends last: (red + 0.2 green) with red and green swapped.
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("1, 0, 0, 1"));
        scene.Add("first.x", Post("return float4(c.r, 0.2, 0, 1);"));
        scene.Add("second.x", Post("return float4(c.g, c.r, 0, 1);"));
        Assert.Equal(["51 255 0"], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// With antialiasing the objects get smooth edges, but what a post effect draws fills the first pixels of the screen
    /// whole, although in Direct3D 9 its rectangle begins in their middle.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Antialias_WithPostEffect(bool isToTexture)
    {
        using var scene = new FxScene(gpu) { Antialias = true, Background = Vector3.UnitZ };
        scene.Add("a.pmx", Solid("1, 0, 0, 1"), right: 0);
        scene.Add("post.x", isToTexture ? Post("return float4(c.r, 1, 0, 1);") : $$"""
            {{PostHeader}}{{ScreenVs}}
            float4 ps() : COLOR0 { return float4(0, 1, 0, 1); }
            technique T < string Script = "ScriptExternal=Color; Pass=P;"; > { pass P < string Script = "Draw=Buffer;"; > { AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; ZEnable = false; {{Pass("ps()", "screen()")}} } }
            """);
        var colors = scene.Render(0, 0.25f, 0.5f, 0.9f).Select(color => color.Split(' ').Select(int.Parse).ToArray()).ToArray();
        Assert.All(colors, color => Assert.Equal(255, color[1]));
        Assert.Equal(255, colors[1][0]);
        Assert.InRange(colors[2][0], 100, 155);
        Assert.Equal(0, colors[3][0]);
        Assert.Equal(isToTexture ? 0 : 255, colors[3][2]);
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void TargetContents_SurviveToNextFrame()
    {
        using var scene = new FxScene(gpu);
        scene.Add("count.x", $$"""
            {{PostHeader}}{{ScreenVs}}
            texture2D Sum : RENDERCOLORTARGET < int Width = 1; int Height = 1; string Format = "R32F"; >;
            sampler S = sampler_state { texture = <Sum>; };
            float4 add() : COLOR0 { return 1; }
            float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r / 5, 0, 0, 1); }
            technique T < string Script = "ScriptExternal=Color; RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
              pass Add < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; {{Pass("add()", "screen()")}} }
              pass Show < string Script = "Draw=Buffer;"; > { ZEnable = false; {{Pass("show()", "screen()")}} }
            }
            """);
        Assert.Equal(["51 0 0", "102 0 0", "153 0 0"], Enumerable.Range(0, 3).Select(_ => scene.Render()[0]));
        gpu.CheckDebugLayer();
    }

    /// <summary>A list of materials is the same when it has the same numbers: one that is made anew for each frame changes nothing.</summary>
    [Fact]
    public void TargetContents_SurviveNewListsOfMaterials()
    {
        using var scene = new FxScene(gpu);
        var state = scene.Add("a.pmx");
        scene.Assign(state, "main", "count.fx", $$"""
            {{Vs}}
            texture2D Sum : RENDERCOLORTARGET < int Width = 1; int Height = 1; string Format = "R32F"; >;
            sampler S = sampler_state { texture = <Sum>; };
            float4 add() : COLOR0 { return 1; }
            float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r / 5, 0, 0, 1); }
            technique T < string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
              pass Add { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; CullMode = NONE; {{Pass("add()")}} }
              pass Show { ZEnable = false; AlphaBlendEnable = false; CullMode = NONE; {{Pass("show()")}} }
            }
            """, 0);
        var colors = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            state.Effects = [.. state.Effects.Select(effect => effect with { Materials = [.. effect.Materials!] })];
            colors.Add(scene.Render()[0]);
        }

        Assert.Empty(scene.Renderer.Warnings);
        Assert.Equal(3, colors.Distinct().Count());
        gpu.CheckDebugLayer();
    }

    /// <summary>The first post effect hides nothing of what comes with it: an effect that cannot be read is left out.</summary>
    [Fact]
    public void BrokenPostEffect_IsLeftOut()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("1, 0, 0, 1"));
        scene.Add("post.x", Post("return nothing;"), right: -2);
        Assert.Equal([Red], scene.Render());
        Assert.Contains("post.x", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void SameNameEffect_IsTakenByItself()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("a.fx", Solid("0, 1, 0, 1"));
        scene.Add("a.pmx");
        Assert.Equal([Green], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>"negi[effect.fx].x" is in the documentation of MME. Other things in brackets are only part of the name.</summary>
    [Theory]
    [InlineData("a[green.fx].pmx", "green.fx", null, Green)]
    [InlineData("a [1] [Green.FX].pmx", "green.fx", null, Green)]
    [InlineData("a[green.fx].pmx", "green.fx", "a[green.fx].fx", Green)]
    [InlineData("a[missing.fx].pmx", "a[missing.fx].fx", null, Green)]
    [InlineData("a[v2].pmx", "a[v2].fx", null, Green)]
    [InlineData("a[green.fx]b.pmx", "green.fx", null, Blue)]
    [InlineData("green.fx].pmx", "green.fx", null, Blue)]
    [InlineData("a[.fx].pmx", ".fx", null, Blue)]
    [InlineData("a[green].pmx", "green.fx", null, Blue)]
    public void EffectInTheName_IsTakenByItself(string model, string green, string? red, string expected)
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write(green, Solid("0, 1, 0, 1"));
        if (red is not null)
        {
            scene.Files.Write(red, Solid("1, 0, 0, 1"));
        }

        scene.Add(model);
        Assert.Equal([expected], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void MaterialEffect_ReplacesOnlyItsMaterials()
    {
        using var scene = new FxScene(gpu);
        var a = scene.Add("a.pmx", Solid("1, 0, 0, 1"), materials: 2);
        scene.Assign(a, "main", "second.fx", Solid("0, 1, 0, 1"), 1);
        Assert.Equal([Red, Green], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Semantics_ValuesOfMaterialAndLight()
    {
        using var scene = new FxScene(gpu);
        var a = scene.Add("a.pmd", Show("""
            float4 MaterialDiffuse : DIFFUSE < string Object = "Geometry"; >;
            float3 MaterialAmbient : AMBIENT < string Object = "Geometry"; >;
            float3 MaterialEmissive : EMISSIVE < string Object = "Geometry"; >;
            float3 MaterialSpecular : SPECULAR < string Object = "Geometry"; >;
            float Power : SPECULARPOWER < string Object = "Geometry"; >;
            float3 LightAmbient : AMBIENT < string Object = "Light"; >;
            float3 LightDirection : DIRECTION < string Object = "Light"; >;
            float3 CameraPosition : POSITION < string Object = "Camera"; >;
            float3 CameraDirection : DIRECTION < string Object = "Camera"; >;
            float4x4 ViewInverse : VIEWINVERSE;
            float4x4 ViewTransposed : VIEWTRANSPOSE;
            float4 Mul : MULTIPLYINGTEXTURE; float4 Add : ADDINGTEXTURE;
            bool use_toon; bool use_texture; int SubsetCount; int VertexCount;
            bool ok(float3 a, float3 b) { return all(abs(a - b) < 0.001); }
            """, """
            ok(MaterialDiffuse.rgb, float3(0.1, 0.2, 0.3)) && ok(MaterialAmbient, float3(0.1, 0.2, 0.3)) && ok(MaterialEmissive, float3(0.4, 0.5, 0.6)) && ok(MaterialSpecular, 0.7) && Power == 9,
            ok(LightAmbient, 1) && ok(LightDirection, float3(-0.408248, -0.816497, 0.408248)) && ok(CameraPosition, float3(0, 0, -2)) && ok(CameraDirection, float3(0, 0, 1)) && ok(ViewInverse._41_42_43, float3(0, 0, -2)) && ok(ViewTransposed._14_24_34, float3(0, 0, 2)),
            all(Mul == 1) && all(Add == 0.5) && use_toon && !use_texture && SubsetCount == 1 && VertexCount == 4, 1
            """));
        a.Materials[0] = new MaterialState { Diffuse = new Vector4(0.1f, 0.2f, 0.3f, 1), Ambient = new Vector3(0.4f, 0.5f, 0.6f), Specular = new Vector3(0.7f), SpecularPower = 9, TextureAdd = new Vector4(0.5f) };
        Assert.Equal(["255 255 255"], scene.Render());
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void MaterialTextures_ToonAndWarnings()
    {
        using var scene = new FxScene(gpu);
        PngWriter.Save(Path.Combine(scene.Files.Folder, "緑.png"), TestImages.Solid(2, 2, 0, 255, 0));
        PngWriter.Save(Path.Combine(scene.Files.Folder, "toon.png"), TestImages.Solid(1, 4, 255, 0, 0).Fill(0, 3, 1, 1, 0, 0, 255));
        var a = scene.Add("a.pmx", Show("""
            texture T : MATERIALTEXTURE; sampler TS = sampler_state { texture = <T>; };
            texture U : MATERIALTOONTEXTURE; sampler US = sampler_state { texture = <U>; MINFILTER = POINT; MAGFILTER = POINT; };
            texture Own < string ResourceName = "緑.png"; >; sampler OS = sampler_state { texture = <Own>; };
            texture Gone < string ResourceName = "無い.png"; >; sampler GS = sampler_state { texture = <Gone>; };
            float3 Toon : TOONCOLOR; bool use_texture;
            """, "tex2D(US, float2(0.5, 0)).r + tex2D(GS, 0.5).r, use_texture && all(tex2D(TS, 0.5) == tex2D(OS, 0.5)), Toon.b, 1"));
        a.Model.Textures = ["緑.png", "toon.png"];
        a.Model.TexturePaths = [.. a.Model.Textures.Select(name => Path.Combine(scene.Files.Folder, name))];
        (a.Model.Materials[0].TextureIndex, a.Model.Materials[0].ToonIndex) = (0, 1);

        // The colour of the toon is divided by 256.
        Assert.Equal(["255 255 254"], scene.Render());
        Assert.Contains("無い.png", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Textures of models have all levels: the recording says one, as D3D9 does of levels it makes itself, but the pictures show
    /// the smaller ones. As recorded, MMD sets the anisotropy of the first three samplers to 16.
    /// </summary>
    [Fact]
    public void MaterialTexture_LevelsAndAnisotropy()
    {
        using var scene = new FxScene(gpu);
        PngWriter.Save(Path.Combine(scene.Files.Folder, "a.png"), TestImages.Solid(8, 8, 0, 255, 0));
        var a = scene.Add("a.pmx", Show("""
            texture T : MATERIALTEXTURE;
            sampler A : register(s2) = sampler_state { texture = <T>; };
            sampler B : register(s3) = sampler_state { texture = <T>; };
            sampler C : register(s1) = sampler_state { texture = <T>; MAXANISOTROPY = 4; };
            """, "tex2D(A, 0.5).r, tex2D(B, 0.5).g, tex2D(C, 0.5).b, 1"));
        a.Model.Textures = ["a.png"];
        a.Model.TexturePaths = [Path.Combine(scene.Files.Folder, "a.png")];
        a.Model.Materials[0].TextureIndex = 0;
        Assert.Equal(["0 255 0"], scene.Render());
        var textures = Assert.Single(scene.Renderer.Log.Draws).Textures;
        Assert.All(textures, entry => Assert.Equal(4, entry.Texture!.Levels));
        Assert.Equal([(1, 4), (2, 16), (3, 1)], textures.OrderBy(entry => entry.Register).Select(entry => (entry.Register, entry.Sampler.MaxAnisotropy!.Value)));
        gpu.CheckDebugLayer();
    }

    /// <summary>D3DX makes the smaller levels of an effect's texture and rounds halves up; a graphics card may round them down.</summary>
    [Fact]
    public void SmallerLevelsOfFiles_AreThoseOfD3dx()
    {
        using var scene = new FxScene(gpu);
        PngWriter.Save(Path.Combine(scene.Files.Folder, "a.png"), new Image(2, 2, [0, 1, 255, 255, 1, 2, 255, 255, 0, 2, 254, 255, 1, 1, 255, 255]));
        scene.Add("a.pmx", Show("""
            texture2D T < string ResourceName = "a.png"; >;
            sampler S = sampler_state { texture = <T>; MinFilter = POINT; MagFilter = POINT; MipFilter = POINT; };
            """, "round(tex2Dlod(S, float4(0.5, 0.5, 0, 1)) * 255) * float4(10, 10, 1, 1) / 255"));
        Assert.Equal(["10 20 255"], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>As recorded with IA, whose skin has a power of 0.</summary>
    [Theory]
    [InlineData(0, "10 0 0")]
    [InlineData(5, "255 0 0")]
    public void SpecularPower_IsAtLeastATenth(float power, string expected)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Show("float Power : SPECULARPOWER;", "Power * 100 / 255, 0, 0, 1")).Materials[0].SpecularPower = power;
        Assert.Equal([expected], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>MMD counts the rows of the file, but in the picture stretched to a power of two: 99 of 128 for a toon with 100.</summary>
    [Theory]
    [InlineData(100, 153, 155)] // Row 77.2 of the file, not the last one with 198.
    [InlineData(64, 126, 126)]
    public void ToonColor_IsInTheStretchedPicture(int rows, int least, int most)
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "toon.png");
        PngWriter.Save(file, new Image(1, rows, [.. Enumerable.Range(0, rows).SelectMany(row => new[] { (byte)(row * 2), (byte)0, (byte)0, (byte)255 })]));
        using var textures = new TextureFiles(gpu.Gpu, Assert.Fail);
        Assert.InRange(textures.ToonColor(new ModelData { TexturePaths = [file] }, new Material { ToonIndex = 0 }).X * 256, least, most);
    }

    [Fact]
    public void PictureThatDoesNotFitIntoMemory_IsAWarning()
    {
        var warnings = new List<string>();
        using var textures = new TextureFiles(gpu.Gpu, warnings.Add);
        Assert.Null(textures.TryLoad<string>("big.png", () => throw new OutOfMemoryException()));
        Assert.Contains("big.png", Assert.Single(warnings));
    }

    /// <summary>The usual size of a "16K" sky costs only that texture.</summary>
    [Fact]
    public void HdrPictureOfTwoGigabytes_IsAWarning()
    {
        using var folder = new TempFolder();
        var warnings = new List<string>();
        using var textures = new TextureFiles(gpu.Gpu, warnings.Add);
        Assert.Null(textures.Load(folder.Write("空.hdr", TestImageFiles.HdrOfOneColour(16384, 8192)), SmallerLevels.D3dx));
        Assert.Contains("空.hdr", Assert.Single(warnings));
        Assert.Contains("16384x8192", warnings[0]);

        // The same kind of file in a usual size.
        Assert.NotNull(textures.Load(folder.Write("小.hdr", TestImageFiles.HdrOfOneColour(1024, 512)), SmallerLevels.D3dx));
        Assert.Single(warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>No recording shows what MMD does with these.</summary>
    [Theory]
    [InlineData(4, 2, false)]
    [InlineData(3, 2, true)]
    [InlineData(4, 3, true)]
    public void HdrPicture_OfAnotherSizeThanAPowerOfTwo_IsSaid(int width, int height, bool isSaid)
    {
        using var folder = new TempFolder();
        var warnings = new List<string>();
        using var textures = new TextureFiles(gpu.Gpu, warnings.Add);
        var file = Path.Combine(folder.Path, "a.hdr");
        File.WriteAllBytes(file, TestImageFiles.All["hdr-flat"](width, height));
        var texture = textures.Load(file, SmallerLevels.None)!;
        Assert.Equal((width, height), (texture.Width, texture.Height));
        Assert.Equal(isSaid ? 1 : 0, warnings.Count);
        Assert.All(warnings, warning => Assert.Contains($"{width}x{height}", warning));
    }

    [Fact]
    public void NonFiniteParameter_WarnsOncePerEffect()
    {
        using var scene = new FxScene(gpu);
        var a = scene.Add("a.pmx", Show("float Power : SPECULARPOWER;", "1, Power < 0, 0, 1"), materials: 3);
        foreach (var material in a.Materials)
        {
            material.SpecularPower = float.PositiveInfinity;
        }

        scene.Render();
        scene.Render();
        Assert.Contains("0.fx", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>What MMD gives its own shaders for the shadow map in four recordings: other cameras, another light, and mode 2.</summary>
    [Fact]
    public void LightMatrix_AsRecorded()
    {
        Check("scene1", new(0, 10, 0), 45, 0, 0, new(-0.5f, -1, 0.5f), ShadowMode.Mode1,
        [
            0.020124612f, 0.0041079191f, 0.00033806072f, 0.0020539595f,
            -0.010062306f, 0.0082158381f, 0.00067612145f, 0.0041079191f,
            0, 0.020539595f, 0.0058238176f, 0.010269797f,
            0.10062306f, -0.15787643f, 0.35864848f, 1.4210618f,
        ]);
        Check("check_ia_near", new(0, 14, 0), 24, 5, -20, new(-0.5f, -1, 0.5f), ShadowMode.Mode1,
        [
            0.017271878f, 0.011115631f, 0.0020899887f, 0.0055578155f,
            -0.012354277f, 0.0040152036f, -0.00037403719f, 0.0020076018f,
            -0.0074366755f, 0.01914604f, 0.0054754289f, 0.00957302f,
            0.17295982f, -0.54356593f, 0.24946252f, 1.228217f,
        ]);
        Check("check_ia", new(0, 9, 2), 60, 15, 30, new(0.6f, -0.7f, -0.4f), ShadowMode.Mode1,
        [
            0.017189451f, -0.0055070207f, -0.00036927988f, -0.0027535104f,
            0.0077011925f, -0.014189266f, -0.0047227042f, -0.0070946328f,
            0.012307092f, 0.016570685f, 0.0034710213f, 0.0082853427f,
            -0.093924925f, 0.30618918f, 0.37861249f, 1.6530945f,
        ]);
        Check("check_stage_ss2", new(0, 9, 2), 60, 15, 30, new(0.6f, -0.7f, -0.4f), ShadowMode.Mode2,
        [
            0.025784176f, -0.0082605314f, -0.0031227903f, -0.0082605314f,
            0.011551788f, -0.021283899f, -0.011817337f, -0.021283899f,
            0.018460637f, 0.024856027f, 0.011756363f, 0.024856027f,
            -0.14088738f, 0.95928383f, 1.0317072f, 2.9592838f,
        ]);

        static void Check(string scene, Vector3 target, float distance, float x, float y, Vector3 light, ShadowMode mode, float[] expected)
        {
            var camera = new Camera(target, distance, new Vector3(x, y, 0) * MathF.PI / 180, 0.5f, 1.5f);
            var matrix = LightMatrices.View(new Light(Vector3.Normalize(light), Vector3.One, light.Length()), camera) * LightMatrices.Projection(mode, 0.01125f);
            for (var i = 0; i < 16; i++)
            {
                Assert.True(MathF.Abs(expected[i] - matrix[i / 4, i % 4]) < 2e-6f, $"{scene}: {i / 4},{i % 4} is {matrix[i / 4, i % 4]}, not {expected[i]}");
            }
        }
    }

    /// <summary>
    /// With ray-mmd as it is, every draw has the geometry, states, targets, textures and constants it has in MMD. Then the
    /// log is damaged, to see that the comparison notices it.
    /// </summary>
    [Theory]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    [InlineData("scene2_nosky")]
    [InlineData("scene3")]
    [InlineData("check_ray_mat")]
    public void RayMmd_DrawsAsRecorded(string name)
    {
        TestPaths.Require("ray:");
        TestPaths.Require("rayfull:");
        TestPaths.Require("mmd:");
        var reference = File.ReadAllText(Path.Combine(TestPaths.Require("reference:"), name, "run1", "frame.json"));
        var data = TestData.Find(AppContext.BaseDirectory);
        using var renderer = new FrameRenderer(gpu.Gpu);
        renderer.Render(StillScene.Build(SceneFile.Load(Path.Combine(TestPaths.Scenes, name + ".json")), data));
        gpu.CheckDebugLayer();

        var frame = new RecordedFrame(reference, renderer.Log);
        var differences = frame.Compare();
        Assert.DoesNotContain(differences, found => frame.NameOf(found) is null);

        // Each accepted difference is there, or its entry is no longer needed: only this sky has clouds, and no accessory is seen.
        string[] elsewhere = name == "scene3" ? ["an accessory is drawn in parts"] : ["an accessory is drawn in parts", "the time of the clouds"];
        Assert.Equal(RecordedFrame.AcceptedNames.Except(elsewhere).Order(), differences.Select(frame.NameOf).Distinct().Order());

        // Every single value, one event after the other: each has to be reported, also where a difference is accepted.
        var damaged = 0;
        for (var i = 0; i < frame.Actual.Count; i++)
        {
            foreach (var damage in (Func<JsonNode, bool, JsonNode?>[])[Nudge, (_, _) => "NaN"])
            {
                var intact = frame.Actual[i]!;
                var copy = intact.DeepClone();
                var fields = Damage(copy, frame.Draws[i], field => frame.Constants(i, field), damage);
                frame.Actual[i] = copy;
                Assert.Empty(fields.Except(frame.Compare(i).Where(found => frame.NameOf(found) is null).Select(found => found.Field)));
                frame.Actual[i] = intact;
                damaged += fields.Count;
            }
        }

        Assert.InRange(damaged, 20_000, int.MaxValue);
        Assert.DoesNotContain(frame.Compare(), found => frame.NameOf(found) is null);

        // And a draw too few.
        frame.Actual.RemoveAt(frame.Actual.Count / 2);
        Assert.Contains(frame.Compare(), found => found.Field == "count");
    }

    /// <summary>As little as has to be noticed: three times the tolerance for a constant, one more for a whole number.</summary>
    private static JsonNode? Nudge(JsonNode value, bool isConstant) => value.GetValueKind() switch
    {
        JsonValueKind.String => value.GetValue<string>() == "NaN" ? 0 : value.GetValue<string>() + "?",
        _ when value.GetValue<double>() == 0 || (!isConstant && value.ToJsonString().AsSpan().IndexOfAny(".eE") < 0) => value.GetValue<double>() + 1,
        _ => value.GetValue<double>() * 1.0003,
    };

    /// <summary>Changes all values of an event that are compared, and returns the names of their fields.</summary>
    private static List<string> Damage(
        JsonNode entry, LogDraw? draw, Func<string, IEnumerable<(int Reference, int Actual)>> constants, Func<JsonNode, bool, JsonNode?> damage)
    {
        var fields = new List<string>();
        Change(entry["viewport"]!, "viewport.", ["x", "y", "width", "height", "minZ", "maxZ"]);
        for (var i = 0; i < 4; i++)
        {
            Replace(entry["renderTargets"]!, i, $"renderTargets[{i}]");
        }

        Replace(entry, "depthStencil", "depthStencil");
        if (draw is null)
        {
            Change(entry, "", ["flags", "color", "z", "stencil"]);
            return fields;
        }

        Change(entry, "", ["call", "object", "material", "technic", "primitiveType", "primitiveCount", "vertexCount", "startIndex"]);
        Change(entry["states"]!, "states.", [.. entry["states"]!.AsObject().Select(state => state.Key)]);
        foreach (var (register, _, _) in draw.Textures)
        {
            if (entry["textures"]![register]?["sampler"] is { } sampler)
            {
                Change(sampler, $"textures[{register}].sampler.", [.. sampler.AsObject().Select(state => state.Key)]);
            }

            Replace(entry["textures"]!, register, $"textures[{register}]");
        }

        foreach (var name in (string[])["vsConstants", "psConstants"])
        {
            foreach (var (_, offset) in constants(name).Where(pair => pair.Actual / 4 < entry[name]!.AsArray().Count))
            {
                var register = entry[name]![offset / 4]!;
                if (damage(register[offset % 4]!, true) is var value && value?.ToJsonString() != register[offset % 4]!.ToJsonString())
                {
                    register[offset % 4] = value;
                    fields.Add($"{name}[{offset / 4}].{"xyzw"[offset % 4]}");
                }
            }
        }

        return fields;

        void Change(JsonNode parent, string prefix, string[] names)
        {
            foreach (var name in names)
            {
                parent[name] = damage(parent[name]!, false);
                fields.Add(prefix + name);
            }
        }

        // Another texture that exists, with other properties; one where none was.
        void Replace(JsonNode parent, object at, string field)
        {
            var known = at is int index ? parent[index] : parent[(string)at];
            if (known is null)
            {
                var added = new JsonObject { ["id"] = 1, ["format"] = 21, ["width"] = 1, ["height"] = 1 };
                if (at is int place)
                {
                    parent[place] = added;
                }

                fields.AddRange(at is int ? [field] : []);
                return;
            }

            known["id"] = known["id"]!.GetValue<int>() == 1 ? 2 : 1;
            fields.Add(field + ".id");
            Change(known, field + ".", [.. known.AsObject().Select(entry => entry.Key).Except(["id", "sampler"])]);
        }
    }
}
