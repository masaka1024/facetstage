using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What standard.fx does with materials that scene 1 does not have.</summary>
[Collection(GpuCollection.Name)]
public sealed class StandardLookTests(GpuFixture gpu)
{
    [Theory]
    [InlineData(1, "255 0 0")]
    [InlineData(0, "0 0 255")]
    public void OpacityZero_DrawsNothing_AndHidesNothing(float opacity, string expected)
    {
        using var scene = new FxScene(gpu);
        scene.Add("front.pmx", z: 0.3f).Materials[0].Diffuse = new Vector4(1, 0, 0, opacity);
        scene.Add("back.pmx", z: 0.6f);

        Assert.Equal([expected], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>As recorded (check_opacity): only the body is missing, as MMD's alpha test drops it. The rest has no such test.</summary>
    [Fact]
    public void OpacityZero_KeepsOutlineAndShadows()
    {
        var opaque = Draw(1);
        Assert.NotEqual(Draw(null), opaque);
        Assert.Equal(opaque, Draw(0));
        gpu.CheckDebugLayer();

        byte[] Draw(float? opacity)
        {
            using var scene = new FxScene(gpu) { Shadow = ShadowMode.Mode1, GroundShadow = true };
            scene.Add("back.pmx", z: 0.6f);
            if (opacity is null)
            {
                return Pixels(scene);
            }

            var state = scene.Add("front.pmx", materials: 2, z: 0, left: -0.5f, right: 0.5f);
            Array.ForEach(state.Model.Materials, material => material.Flags |= MaterialFlags.Edge);

            // Turned around, so that the outline is what the camera sees of it.
            Array.Reverse(state.Model.Indices);
            Array.ForEach(state.Materials, material => (material.Diffuse, material.EdgeSize, material.EdgeColor) = (new Vector4(0, 0, 0, opacity.Value), 1, new Vector4(1, 0, 0, 1)));
            var pixels = Pixels(scene);
            Assert.Equal(
                [(5, 0), (5, 1), (3, 0), (3, 1), (2, 0), (2, 1), (4, 0), (4, 1)],
                scene.Renderer.Log.Draws.Where(draw => draw.Object == 2).Select(draw => (draw.Technic, draw.Material)));
            return pixels;
        }
    }

    /// <summary>
    /// As recorded (check_stage): MMD draws accessories whose switch for the shadow is off as without self shadow, so what stands in the way of the light changes
    /// nothing. Their ambient light is 0.3 less than the light, and the direct one is added: (0.7 + 0.408) * 0.5.
    /// </summary>
    [Theory]
    [InlineData(ShadowMode.Off)]
    [InlineData(ShadowMode.Mode1)]
    [InlineData(ShadowMode.Mode2)]
    public void Accessory_ReceivesNoSelfShadow(ShadowMode shadow)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        scene.Add("a.x").Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0.5f, 1), Ambient = new Vector3(0.4f, 0, 0) };
        Assert.Equal(["102 0 141"], scene.Render());

        // Above what the camera sees, on the way of the light to the middle.
        scene.Add("roof.pmx", z: -0.5f, height: 1.7f);
        Assert.Equal(["102 0 141"], scene.Render());
        Assert.DoesNotContain(scene.Renderer.Log.Draws, draw => draw is { Object: 1, Technic: 2 });
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// As in the bundled samples: with its switch on, an accessory receives the self shadow. There only the direct light is missing, (0.7 + 0.408) * 0.5 becomes 0.7 * 0.5, and the
    /// light of its own stays. It throws one as well.
    /// </summary>
    [Theory]
    [InlineData(ShadowMode.Off, "102 0 141", false)]
    [InlineData(ShadowMode.Mode1, "102 0 89", true)]
    [InlineData(ShadowMode.Mode2, "102 0 89", true)]
    public void AccessoryWithShadow_ReceivesAndThrowsIt(ShadowMode shadow, string shaded, bool isThrown)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        var state = scene.Add("a.x");
        state.Panel = Panel(hasShadow: true);
        state.Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0.5f, 1), Ambient = new Vector3(0.4f, 0, 0) };
        Assert.Equal(["102 0 141"], scene.Render());
        Assert.Equal(isThrown ? [5, 2] : [1], scene.Renderer.Log.Draws.Select(draw => draw.Technic));

        // Above what the camera sees, on the way of the light to the middle.
        scene.Add("roof.pmx", z: -0.5f, height: 1.7f);
        Assert.Equal([shaded], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>As in the bundled samples: the ambient light of accessories is 0.3 less than the light also where that is below 0; only the sum is kept from 0 to 1.</summary>
    [Fact]
    public void Accessory_InWeakLight_LosesDirectLight()
    {
        using var scene = new FxScene(gpu) { LightColor = new Vector3(0.1f) };
        scene.Add("a.x").Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0.5f, 1) };
        Assert.Equal(["0 0 27"], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>As in the bundled samples (lights) and move_parent.</summary>
    [Theory]
    [InlineData(false, 1, "102 0 0")]
    [InlineData(false, 0.5f, "51 0 128")]
    [InlineData(true, 1, "102 0 255")]
    [InlineData(true, 0.5f, "51 0 255")]
    public void Accessory_CoversOrAdds_AsMuchAsItsOpacity(bool isAdditive, float opacity, string expected)
    {
        using var scene = new FxScene(gpu) { Background = Vector3.UnitZ };
        var state = scene.Add("a.x");
        (state.IsAdditive, state.Panel) = (isAdditive, Panel(opacity: opacity));
        state.Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0, 1), Ambient = new Vector3(0.4f, 0, 0) };
        Assert.Equal([expected], scene.Render());
        gpu.CheckDebugLayer();
    }

    private static AccessoryValues Panel(float opacity = 1, bool hasShadow = false) => new(true, Vector3.Zero, Vector3.Zero, 1, opacity, hasShadow, default, Matrix4x4.Identity);

    /// <summary>An accessory with screen.bmp shows the picture before, in the bundled samples all of it with setting 1 and the middle with setting 2.</summary>
    [Theory]
    [InlineData(ScreenCapture.Whole, "255 0 0", "0 255 0")]
    [InlineData(ScreenCapture.Middle, "0 255 0", "0 255 0")]
    public void ScreenBmp_ShowsThePictureBefore(ScreenCapture capture, string side, string middle)
    {
        // The left and right eighth of 32:18 is what 4:3 leaves out. There the first picture is red, else green.
        using var scene = new FxScene(gpu, 128, 72) { ScreenCapture = capture };
        var screen = AddScreen(scene);
        var edge = 0.75f * HalfSeen(LightZ);
        AddLight(scene, -1, -edge, Vector3.UnitX);
        AddLight(scene, -edge, edge, Vector3.UnitY);
        AddLight(scene, edge, 1, Vector3.UnitX);
        scene.Render();

        foreach (var item in scene.Objects.Where(item => item != screen))
        {
            item.Visible = false;
        }

        Assert.Equal([side, middle, side], scene.Render(0.04f, 0.5f, 0.96f));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ScreenBmp_BeginsAnewWithAnotherFilm()
    {
        using var scene = new FxScene(gpu) { ScreenCapture = ScreenCapture.Whole, Film = new object() };
        AddScreen(scene);
        var light = AddLight(scene, -1, 1, Vector3.UnitX);
        Assert.Equal(["255 0 0"], scene.Render());
        light.Visible = false;
        Assert.Equal(["255 0 0"], scene.Render());

        scene.Film = new object();
        Assert.Equal(["255 255 255"], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>Hidden for a picture, it goes on afterwards with the picture before.</summary>
    [Fact]
    public void ScreenBmp_HiddenForAPicture_GoesOn()
    {
        using var scene = new FxScene(gpu) { ScreenCapture = ScreenCapture.Whole, Film = new object() };
        var screen = AddScreen(scene);
        var light = AddLight(scene, -1, 1, Vector3.UnitX);
        scene.Render();
        screen.Visible = false;
        Assert.Equal(["255 0 0"], scene.Render());
        (screen.Visible, light.Visible) = (true, false);
        Assert.Equal(["255 0 0"], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The first picture of a film has itself in its screen, not white. An effect that adds up what it drew does not notice that something was drawn before: it goes on by one.
    /// What only calculates a colour is in the screen as well; an effect with textures of its own is missing there in this one picture.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScreenBmp_FirstPictureOfAFilm_ShowsItself(bool keeps)
    {
        using var scene = new FxScene(gpu) { ScreenCapture = ScreenCapture.Whole, Film = new object() };
        AddScreen(scene, isMirrored: true);

        // The left half, with an effect. Right of it is the screen, which shows the left half there.
        var light = AddLight(scene, -1, 0, Vector3.UnitX);
        const string sum = "texture Sum : RENDERCOLORTARGET < int Width = 1; int Height = 1; string Format = \"A8R8G8B8\"; int Miplevels = 1; >;\nsampler SumMap = sampler_state { texture = <Sum>; };\n";
        scene.Assign(light, "main", "light.fx", keeps
            ? $$"""
                {{sum}}{{FxScene.Vs}}
                float4 add() : COLOR0 { return float4(0.2, 0, 0, 1); }
                float4 show() : COLOR0 { return float4(tex2D(SumMap, 0.5).r, 0, 0, 1); }
                technique Main < string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; >
                {
                    pass Add < string Script = "Draw=Geometry;"; > { AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; {{FxScene.Pass("add()")}} }
                    pass Show < string Script = "Draw=Geometry;"; > { AlphaBlendEnable = false; {{FxScene.Pass("show()")}} }
                }
                """
            : FxScene.Solid("0, 0, 1, 1"));
        var pictures = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            scene.Film = new object();
            pictures.Add(string.Join(", ", scene.Render(0.25f, 0.75f)));
        }

        Assert.Equal(keeps ? ["51 0 0, 255 0 0", "102 0 0, 255 0 0", "153 0 0, 255 0 0"] : ["0 0 255, 0 0 255", "0 0 255, 0 0 255", "0 0 255, 0 0 255"], pictures);
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>The same for an effect for the whole screen, which adds up the finished scene. What carries it is not to be seen in the stage's screen.</summary>
    [Fact]
    public void ScreenBmp_FirstPictureOfAFilm_LeavesPostEffectsAlone()
    {
        using var scene = new FxScene(gpu) { ScreenCapture = ScreenCapture.Whole, Film = new object() };
        AddScreen(scene, isMirrored: true);
        AddLight(scene, -1, 0, new Vector3(0.2f, 0, 0));
        scene.Add("post.x", $$"""
            {{FxScene.PostHeader}}{{FxScene.ScreenVs}}
            float4 Clear = {0, 0, 0, 0};
            float ClearDepth = 1;
            texture Scene : RENDERCOLORTARGET < float2 ViewportRatio = {1, 1}; string Format = "A8R8G8B8"; int Miplevels = 1; >;
            texture Depth : RENDERDEPTHSTENCILTARGET < float2 ViewportRatio = {1, 1}; string Format = "D24S8"; >;
            texture Sum : RENDERCOLORTARGET < float2 ViewportRatio = {1, 1}; string Format = "A8R8G8B8"; int Miplevels = 1; >;
            sampler SceneMap = sampler_state { texture = <Scene>; MinFilter = POINT; MagFilter = POINT; };
            sampler SumMap = sampler_state { texture = <Sum>; MinFilter = POINT; MagFilter = POINT; };
            float4 add(float2 t : TEXCOORD0) : COLOR0 { return float4(tex2D(SceneMap, t).rgb, 1); }
            float4 show(float2 t : TEXCOORD0) : COLOR0 { return float4(tex2D(SumMap, t).rgb, 1); }
            technique Main < string Script = "RenderColorTarget0=Scene; RenderDepthStencilTarget=Depth; ClearSetColor=Clear; ClearSetDepth=ClearDepth; Clear=Color; Clear=Depth; ScriptExternal=Color; RenderColorTarget0=Sum; RenderDepthStencilTarget=; Pass=Add; RenderColorTarget0=; Pass=Show;"; >
            {
                pass Add < string Script = "Draw=Buffer;"; > { AlphaTestEnable = false; ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; {{FxScene.Pass("add()", "screen()")}} }
                pass Show < string Script = "Draw=Buffer;"; > { AlphaTestEnable = false; ZEnable = false; AlphaBlendEnable = false; {{FxScene.Pass("show()", "screen()")}} }
            }
            """).Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0, 1), Ambient = Vector3.UnitY };
        var pictures = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            scene.Film = new object();
            pictures.Add(string.Join(", ", scene.Render(0.25f, 0.75f)));
        }

        Assert.Empty(scene.Renderer.Warnings);
        Assert.Equal(["51 0 0, 51 0 0", "102 0 0, 102 0 0", "153 0 0, 153 0 0"], pictures);
        gpu.CheckDebugLayer();
    }

    /// <summary>Only the first picture of a film costs more, and only when the screen is seen.</summary>
    [Fact]
    public void ScreenBmp_DrawsMoreOnlyAtTheBeginningOfAFilm()
    {
        using var scene = new FxScene(gpu) { ScreenCapture = ScreenCapture.Whole, Film = new object() };
        var screen = AddScreen(scene);
        AddLight(scene, -1, 0, Vector3.UnitX);
        Assert.True(Drawings() > 1);
        Assert.Equal(1, Drawings());
        scene.Film = new object();
        Assert.True(Drawings() > 1);
        screen.Visible = false;
        scene.Film = new object();
        Assert.Equal(1, Drawings());
        screen.Visible = true;
        Assert.Equal(1, Drawings());
        scene.ScreenCapture = ScreenCapture.Off;
        scene.Film = new object();
        Assert.Equal(1, Drawings());
        gpu.CheckDebugLayer();

        int Drawings()
        {
            var before = scene.Renderer.Drawings;
            scene.Render();
            return scene.Renderer.Drawings - before;
        }
    }

    /// <summary>As recorded (check_stage): then the material has no texture, when the accessory throws no shadows.</summary>
    [Fact]
    public void ScreenBmp_WithoutCapture_IsNoTexture()
    {
        using var scene = new FxScene(gpu) { ScreenCapture = ScreenCapture.Whole };
        AddScreen(scene);
        AddLight(scene, -1, 1, Vector3.UnitX).Visible = false;
        Assert.Equal(["255 255 255"], scene.Render());
        scene.Background = Vector3.UnitZ;
        scene.ScreenCapture = ScreenCapture.Off;
        Assert.Equal(["255 255 255"], scene.Render());
        Assert.Contains("screen.bmp", Assert.Single(scene.Renderer.Warnings));
        Assert.All(scene.Renderer.Log.Draws, draw => Assert.DoesNotContain(draw.Textures, item => item.Texture is not null));
        gpu.CheckDebugLayer();
    }

    /// <summary>As recorded (the pictures of the folder screen): an accessory that throws shadows then shows black, another one its colour. Its keys can turn that from one frame to the next.</summary>
    [Fact]
    public void ScreenBmp_WithoutCapture_IsBlackWithShadows()
    {
        using var scene = new FxScene(gpu) { ScreenCapture = ScreenCapture.Off, Background = Vector3.UnitZ };
        var screen = AddScreen(scene);
        foreach (var hasShadow in new[] { true, true, false, true })
        {
            screen.Panel = new AccessoryValues(true, default, default, 1, 1, hasShadow, default, Matrix4x4.Identity);
            Assert.Equal([hasShadow ? "0 0 0" : "255 255 255"], scene.Render());
        }

        Assert.Contains("screen.bmp", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    private const float ScreenZ = 0.5f, LightZ = 0.4f;

    /// <summary>What the camera of <see cref="FxScene"/> sees at z goes from minus this to this.</summary>
    private static float HalfSeen(float z) => (2 + z) * MathF.Tan(MathF.PI / 12);

    /// <summary>A rectangle whose texture fills the picture and counts as it is.</summary>
    private static ObjectState AddScreen(FxScene scene, bool isMirrored = false)
    {
        var state = scene.Add("stage.x", z: ScreenZ, change: model =>
        {
            (model.Textures, model.TexturePaths, model.Materials[0].TextureIndex) = (["screen.bmp"], [null], 0);
            foreach (ref var vertex in model.Vertices.AsSpan())
            {
                vertex.Uv = (new Vector2(isMirrored ? -vertex.Position.X : vertex.Position.X, -vertex.Position.Y) / HalfSeen(ScreenZ) / 2) + new Vector2(0.5f);
            }
        });
        state.Materials[0] = new MaterialState { Diffuse = Vector4.One, Ambient = Vector3.One };
        return state;
    }

    private static ObjectState AddLight(FxScene scene, float left, float right, Vector3 color)
    {
        var state = scene.Add("light.x", left: left, right: right, z: LightZ);
        state.Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0, 1), Ambient = color };
        return state;
    }

    /// <summary>
    /// Normals that point apart are shorter in between. Where MMD calculates the light for each pixel, with self shadow, they are
    /// made whole again and the middle has the highlight of its own normal; without, it gets the mean of the corners.
    /// </summary>
    [Theory]
    [InlineData(ShadowMode.Off, "a.pmx", false)]
    [InlineData(ShadowMode.Mode1, "a.pmx", true)]
    [InlineData(ShadowMode.Mode1, "a.x", false)]
    public void Highlight_IsForEachPixelOnlyWithSelfShadow(ShadowMode shadow, string file, bool isForEachPixel)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        var state = scene.Add(file);
        state.Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0, 1), Specular = new Vector3(0, 1, 0), SpecularPower = 60 };
        var halfway = Vector3.Normalize(-Vector3.UnitZ - Vector3.Normalize(new Vector3(-0.5f, -1, 0.5f)));
        FxScene.SetNormals(state, position => halfway + new Vector3(position.X, 0, 0));

        var green = int.Parse(scene.Render()[0].Split(' ')[1]);
        Assert.True(isForEachPixel ? green > 100 : green < 20, $"{green}");
        gpu.CheckDebugLayer();
    }

    /// <summary>Direct3D 9 gives no highlight to what looks away from the light (seen in check_ia_ss0 and check_stage_ss0).</summary>
    [Fact]
    public void Highlight_IsNotOnTheDarkSide_WithoutSelfShadow()
    {
        var light = Vector3.Normalize(new Vector3(-0.5f, -1, 0.5f));
        var across = Vector3.Normalize(Vector3.Cross(light, Vector3.Cross(-Vector3.UnitZ, light)));
        across *= MathF.Sign(-across.Z);

        Assert.NotEqual(["0 0 0"], Render(across - (light * 0.05f)));
        Assert.Equal(["0 0 0"], Render(across + (light * 0.05f)));
        gpu.CheckDebugLayer();

        string[] Render(Vector3 normal)
        {
            using var scene = new FxScene(gpu);
            var state = scene.Add("a.pmx");
            state.Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0, 1), Specular = new Vector3(0, 1, 0), SpecularPower = 1 };
            FxScene.SetNormals(state, _ => normal);
            return scene.Render();
        }
    }

    /// <summary>As recorded: without self shadow the outline ignores its opacity (check_ia_ss0).</summary>
    [Theory]
    [InlineData(ShadowMode.Off, "255 0 0")]
    [InlineData(ShadowMode.Mode1, "128 0 128")]
    public void Outline_IsOpaqueWithoutSelfShadow(ShadowMode shadow, string expected)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        scene.Add("back.pmx", z: 0.6f);
        var state = scene.Add("front.pmx", z: 0);
        state.Model.Materials[0].Flags |= MaterialFlags.Edge;
        Array.Reverse(state.Model.Indices);
        (state.Materials[0].EdgeSize, state.Materials[0].EdgeColor) = (1, new Vector4(1, 0, 0, 0.5f));

        Assert.Equal([expected], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// An outline is as wide as the distance from the camera to the model's second bone says, wherever the first bone or the
    /// camera's target are (check_ia_near and check_ia against scene 1).
    /// </summary>
    [Fact]
    public void Outline_GrowsWithTheDistanceToTheSecondBone()
    {
        var near = Width(Vector3.Zero);
        var far = Width(new Vector3(0, 0, 2));
        Assert.InRange(near, 0.01f, 1);
        Assert.InRange(far / near, 1.999f, 2.001f);

        float Width(Vector3 second)
        {
            using var scene = new FxScene(gpu);
            var state = scene.Add("a.pmx", bones: [new(0, 0, -1), second]);
            state.Materials[0].EdgeSize = 100;
            return ObjectMesh.KeyOf(new DrawState(scene.Frame(), 0, 0, MmdPass.Edge, -1, new Vector2(32, 16), null!)).Width;
        }
    }

    /// <summary>Passes of one frame share vertices only when all they depend on is the same.</summary>
    [Fact]
    public void Vertices_AreSharedOnlyWhenTheyAreTheSame()
    {
        using var scene = new FxScene(gpu);
        var state = scene.Add("a.pmx", materials: 2, bones: [new(0, 0, -1), default]);
        (state.Materials[0].EdgeSize, state.Materials[1].EdgeSize) = (1, 1);
        Assert.Equal(Key(MmdPass.Object), Key(MmdPass.ZPlot, 1));
        Assert.NotEqual(Key(MmdPass.Object), Key(MmdPass.Edge));
        Assert.Equal(Key(MmdPass.Edge), Key(MmdPass.Edge, 1));
        state.Materials[1].EdgeColor = new Vector4(1, 0, 0, 1);
        Assert.NotEqual(Key(MmdPass.Edge), Key(MmdPass.Edge, 1));
        (state.Materials[1].EdgeColor, state.Materials[1].EdgeSize) = (state.Materials[0].EdgeColor, 2);
        Assert.NotEqual(Key(MmdPass.Edge), Key(MmdPass.Edge, 1));

        MeshKey Key(MmdPass pass, int material = 0) => ObjectMesh.KeyOf(new DrawState(scene.Frame(), 0, material, pass, -1, new Vector2(32, 16), null!));
    }

    [Fact]
    public void Vertices_AreThoseOfTheFrame()
    {
        using var scene = new FxScene(gpu);
        var state = scene.Add("a.pmx", change: model => model.Morphs = [new Morph { Name = "半分", Type = MorphType.Vertex, Vertices = [new(1, -Vector3.UnitX), new(2, -Vector3.UnitX)] }]);
        var before = scene.Render(0.25f, 0.75f);
        Assert.Equal(before[0], before[1]);
        state.Pose.Morphs[0] = 1;
        state.Pose.SolveAll();
        Assert.Equal([before[0], "0 0 0"], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// It has the colour of the light, with an opacity of 0.65 (check_ia has another light than scene 1) and of 0.7 for an accessory (look_shadow). The strength darkens the colour
    /// (look_ground_half); without transparency it covers all (look_ground_solid).
    /// </summary>
    [Theory]
    [InlineData("a.pmx", 1, true, 1, 0.65f)]
    [InlineData("a.x", 1, true, 1, 0.7f)]
    [InlineData("a.x", 0.5f, true, 0.5f, 0.7f)]
    [InlineData("a.x", 1, false, 1, 1)]
    [InlineData("a.pmx", 1, false, 1, 1)]
    public void GroundShadow_HasTheColourOfTheLight(string file, float strength, bool isTransparent, float factor, float opacity)
    {
        using var scene = new FxScene(gpu) { LightColor = new Vector3(0.7f, 0.6f, 0.5f), GroundShadowStrength = strength, IsGroundShadowTransparent = isTransparent };
        scene.Add(file);
        Assert.Equal(
            new Vector4(new Vector3(0.7f, 0.6f, 0.5f) * factor, opacity), new DrawState(scene.Frame(), 0, 0, MmdPass.Shadow, -1, new Vector2(32, 16), null!).GroundShadowColor);
    }

    /// <summary>Only with the switch that also is for the self shadow (look_shadow, and check_stage without it).</summary>
    [Theory]
    [InlineData("a.pmx", false, true)]
    [InlineData("a.x", false, false)]
    [InlineData("a.x", true, true)]
    public void GroundShadow_OfAnAccessory_NeedsItsSwitch(string file, bool isOn, bool isDrawn)
    {
        using var scene = new FxScene(gpu) { GroundShadow = true };
        scene.Add(file).Panel = Panel(hasShadow: !isOn);
        scene.Render();
        scene.Objects[0].Panel = Panel(hasShadow: isOn);
        scene.Render();
        Assert.Equal(isDrawn, scene.Renderer.Log.Draws.Any(draw => draw.Technic == 3));
        gpu.CheckDebugLayer();
    }

    /// <summary>As recorded with 0.5 (look_ground_half): it halves the light of accessories without direction and what glows in them, and leaves models alone: (0.7 * 0.5 + 0.408) * 0.5.</summary>
    [Theory]
    [InlineData("a.x", 1, "102 0 141")]
    [InlineData("a.x", 0.5f, "51 0 97")]
    public void GroundShadowStrength_DarkensAccessories(string file, float strength, string expected)
    {
        using var scene = new FxScene(gpu) { GroundShadowStrength = strength };
        scene.Add(file).Materials[0] = new MaterialState { Diffuse = new Vector4(0, 0, 0.5f, 1), Ambient = new Vector3(0.4f, 0, 0) };
        Assert.Equal([expected], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>As recorded (look_noself): a model that is switched off neither throws a self shadow nor receives one.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public void ModelWithoutSelfShadow_NeitherThrowsNorReceives(bool isOn, bool throws, bool receives)
    {
        using var scene = new FxScene(gpu) { Shadow = ShadowMode.Mode1 };
        scene.Add("a.pmx").HasModelSelfShadow = isOn;
        scene.Render();
        Assert.Equal((throws, receives), (scene.Renderer.Log.Draws.Any(draw => draw.Technic == 5), scene.Renderer.Log.Draws.Any(draw => draw.Technic == 2)));
        gpu.CheckDebugLayer();
    }

    /// <summary>As recorded (look_edge): the thickness of the model multiplies that of the material, and the colour of the scene is for PMD only.</summary>
    [Theory]
    [InlineData("a.pmd", 0xFFFF8000)]
    [InlineData("a.pmx", 0xFF0000FF)]
    public void Outline_HasThicknessAndColourOfTheProject(string file, uint color)
    {
        using var scene = new FxScene(gpu) { PmdEdgeColor = new Vector3(255, 128, 0) / 255 };
        var state = scene.Add(file);
        (state.Materials[0].EdgeSize, state.Materials[0].EdgeColor) = (1, new Vector4(0, 0, 1, 1));
        var one = Key();
        state.EdgeSize = 2;
        Assert.Equal((color, one.Width * 2), (one.Color, Key().Width));

        MeshKey Key() => ObjectMesh.KeyOf(new DrawState(scene.Frame(), 0, 0, MmdPass.Edge, -1, new Vector2(32, 16), null!));
    }

    /// <summary>As recorded (look_additive): when the model drawn last is added, the outlines of all are, so black ones cannot be seen.</summary>
    [Theory]
    [InlineData(true, D3D9Blend.One)]
    [InlineData(false, D3D9Blend.InvSrcAlpha)]
    public void Outlines_AreAddedWithTheLastModel(bool isAdditive, D3D9Blend expected)
    {
        using var scene = new FxScene(gpu);
        foreach (var file in new[] { "a.pmx", "b.pmx" })
        {
            var state = scene.Add(file);
            state.Model.Materials[0].Flags |= MaterialFlags.Edge;
            state.IsAdditive = file == "b.pmx" == isAdditive;
        }

        scene.Render();
        Assert.Equal([expected, expected], scene.Renderer.Log.Draws.Where(draw => draw.Technic == 4).Select(draw => draw.States.DestBlend));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Toon 04 only where its picture is used: with self shadow the colour of its last row is all that counts, and that was
    /// recorded. Nothing was recorded of 07 to 10.
    /// </summary>
    [Theory]
    [InlineData(ShadowMode.Off, 3, "トゥーン04")]
    [InlineData(ShadowMode.Mode1, 3, null)]
    [InlineData(ShadowMode.Mode2, 3, null)]
    [InlineData(ShadowMode.Off, 6, "トゥーン07から10")]
    [InlineData(ShadowMode.Mode1, 6, "トゥーン07から10")]
    [InlineData(ShadowMode.Mode2, 9, "トゥーン07から10")]
    public void ToonThatWasNotCompared_IsSaidOncePerModel(ShadowMode shadow, int toon, string? said)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        foreach (var (file, shared, toons) in new[] { ("四.pmx", true, new[] { 4, toon, toon }), ("五.pmx", true, [0, 4, 5]), ("自前.pmx", false, [toon, 4, 5]) })
        {
            var materials = scene.Add(file, materials: 3).Model.Materials;
            for (var i = 0; i < 3; i++)
            {
                (materials[i].SharedToon, materials[i].ToonIndex) = (shared, toons[i]);
            }
        }

        scene.Render();
        scene.Render();
        if (said is not null)
        {
            var warning = Assert.Single(scene.Renderer.Warnings);
            Assert.Contains("四.pmx", warning);
            Assert.Contains(said, warning);
        }
        else
        {
            Assert.Empty(scene.Renderer.Warnings);
        }

        gpu.CheckDebugLayer();
    }

    private byte[] Pixels(FxScene scene) => gpu.Gpu.ReadBack(scene.Renderer.Render(scene.Frame()));

    /// <summary>Without self shadow the toon texture is read, with it MMD's shadow colour counts, which is divided by 256.</summary>
    [Theory]
    [InlineData(ShadowMode.Off, -1, "0 0 255")]
    [InlineData(ShadowMode.Off, 1, "0 0 154")]
    [InlineData(ShadowMode.Mode1, -1, "0 0 255")]
    [InlineData(ShadowMode.Mode1, 1, "0 0 153")]
    public void Toon_DarkensWhatLooksAwayFromTheLight(ShadowMode shadow, int facing, string expected)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        var state = scene.Add("a.pmx");
        (state.Model.Materials[0].SharedToon, state.Model.Materials[0].ToonIndex) = (true, 2);
        FxScene.SetNormals(state, _ => Vector3.UnitZ * facing);

        Assert.Equal([expected], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(ShadowMode.Off, SphereMode.Multiply, "0 0 128")]
    [InlineData(ShadowMode.Off, SphereMode.Add, "64 32 255")]
    [InlineData(ShadowMode.Off, SphereMode.SubTexture, "0 0 128")]
    [InlineData(ShadowMode.Mode1, SphereMode.Multiply, "0 0 128")]
    [InlineData(ShadowMode.Mode1, SphereMode.Add, "64 32 255")]
    public void SphereMap_MultipliesOrAdds(ShadowMode shadow, SphereMode mode, string expected)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        var state = scene.Add("a.pmx");
        var file = Path.Combine(scene.Files.Folder, "球.png");
        state.Model.TexturePaths = [file];
        PngWriter.Save(file, new Image(1, 1, [64, 32, 128, 255]));
        (state.Model.Materials[0].SphereIndex, state.Model.Materials[0].SphereMode) = (0, mode);

        Assert.Equal([expected], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// All ten are part of the program. The last row is the shadow colour, which the recordings give exactly for the first six;
    /// toon 06 is the only one that does not start white.
    /// </summary>
    [Theory]
    [InlineData(1, "255 255 255", "205 205 205")]
    [InlineData(2, "255 255 255", "245 225 225")]
    [InlineData(3, "255 255 255", "154 154 154")]
    [InlineData(4, "255 255 255", "248 239 235")]
    [InlineData(5, "255 255 255", "254 232 223")]
    [InlineData(6, "255 237 97", "195 172 3")]
    [InlineData(7, "255 255 255", null)]
    [InlineData(8, "255 255 255", null)]
    [InlineData(9, "255 255 255", null)]
    [InlineData(10, "255 255 255", null)]
    public void SharedToons_AreShipped(int number, string first, string? last)
    {
        var toon = ImageLoader.Load(Path.Combine(AppContext.BaseDirectory, "Assets", $"toon{number:00}.png"));
        Assert.Equal(first, string.Join(' ', toon.Rgba[..3]));
        Assert.Equal(last ?? string.Join(' ', toon.Rgba[^4..^1]), string.Join(' ', toon.Rgba[^4..^1]));
        Assert.All(toon.Rgba.Chunk(4), pixel => Assert.Equal(255, pixel[3]));
    }
}
