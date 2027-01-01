using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.FxScene;
using Image = FacetStage.Formats.Image;

namespace FacetStage.Tests;

/// <summary>What MME offers beside materials and targets: numbers of vertices, values of textures, the mouse, cubes and volumes.</summary>
[Collection(GpuCollection.Name)]
public sealed class EffectRestTests(GpuFixture gpu)
{
    private const int Move = 0x200, LeftDown = 0x201, LeftUp = 0x202, RightDown = 0x204, RightUp = 0x205, MiddleDown = 0x207, MiddleUp = 0x208;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>Six columns across the picture that call "color" with 0 to 5.</summary>
    private const string Columns = "float4 columns(float2 at : VPOS) : COLOR0 { return color(floor((at.x + 0.5) * 6 / 32)); }\n";

    private static readonly float[] Six = [.. Enumerable.Range(0, 6).Select(i => (i + 0.5f) / 6)];

    /// <summary>The same for a material with self shadow and without.</summary>
    private static string Techniques(string ps, string vs = "vs()") =>
        $"technique T {{ pass P {{ {Pass(ps, vs)} }} }} technique S < string MMDPass = \"object_ss\"; > {{ pass P {{ {Pass(ps, vs)} }} }}\n";

    private static string[] Colors(params (int R, int G, int B)[] colors) => [.. colors.Select(color => $"{color.R} {color.G} {color.B}")];

    // ---- _INDEX

    /// <summary>Four vertices for each material, so their numbers divided by four tell the materials apart. The outlines have the same vertices.</summary>
    [Theory]
    [InlineData("_INDEX", "object")]
    [InlineData("_index", "object")]
    [InlineData("_INDEX", "edge")]
    public void Index_IsTheVertexNumber(string semantic, string pass)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            void numbered(float4 p : POSITION, int index : {{semantic}}, out float4 o : POSITION, out float n : TEXCOORD0) { o = p; n = floor(index / 4 + 0.01); }
            float4 ps(float n : TEXCOORD0) : COLOR0 { return float4(n * 50, 255 - n * 50, 7, 255) / 255; }
            technique T < string MMDPass = "{{pass}}"; > { pass P { CullMode = NONE; {{Pass("ps()", "numbered()")}} } }
            """, materials: 6, change: model =>
            {
                foreach (var material in model.Materials)
                {
                    material.Flags |= MaterialFlags.Edge;
                }
            });
        Assert.Equal(Colors((0, 255, 7), (50, 205, 7), (100, 155, 7), (150, 105, 7), (200, 55, 7), (250, 5, 7)), scene.Render(Six));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>The rectangle of Draw=Buffer: its corners are made of the numbers alone. And a name that only looks like the semantic stays what it is.</summary>
    [Fact]
    public void Index_CountsTheScreenToo()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            static const float _index = 40;
            void corners(float index : _INDEX, out float4 o : POSITION) { o = float4(index == 0 || index == 3 ? -1 : 1, index < 2 ? 1 : -1, 0.5, 1); }
            float4 ps(float2 at : VPOS) : COLOR0 { return float4(at.x < 16 ? 200 : _index, 30, 0, 255) / 255; }
            technique T < string Script = "Pass=P;"; > { pass P < string Script = "Draw=Buffer;"; > { CullMode = NONE; {{Pass("ps()", "corners()")}} } }
            """);
        Assert.Equal(Colors((200, 30, 0), (40, 30, 0)), scene.Render(0.1f, 0.9f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    // ---- TEXTUREVALUE

    /// <summary>Fills "Map" with the places of its pixels at the end of the frame, and shows "color" before.</summary>
    private static string ValueEffect(int width, int height, string declaration, string color, string format = "A8R8G8B8", string blue = "100") => $$"""
        {{Vs}}
        float Now : TIME;
        texture2D Map : RENDERCOLORTARGET < int Width = {{width}}; int Height = {{height}}; int Miplevels = 1; string Format = "{{format}}"; >;
        {{declaration}}
        float4 fill(float2 at : VPOS) : COLOR0 { return float4(at.x * 10 + 10, at.y * 10 + 10, {{blue}}, 255) / 255; }
        float4 color(float n) { {{color}} }
        {{Columns}}
        technique T < string Script = "Pass=Show; RenderColorTarget0=Map; Pass=Fill; RenderColorTarget0=;"; > {
          pass Show { ZEnable = false; {{Pass("columns()")}} }
          pass Fill < string Script = "Draw=Buffer;"; > { ZEnable = false; CullMode = NONE; AlphaBlendEnable = false; {{Pass("fill()")}} }
        }
        """;

    [Theory]
    [InlineData(1, 3, "[3]", "return n < 1 ? A[0] : n < 2 ? A[1] : A[2];", "10 10 100|10 20 100|10 30 100")]
    [InlineData(3, 1, "[3]", "return n < 1 ? A[0] : n < 2 ? A[1] : A[2];", "10 10 100|20 10 100|30 10 100")]
    [InlineData(3, 2, "[2][3]", "return n < 1 ? A[0][1] : n < 2 ? A[1][0] : A[1][2];", "20 10 100|10 20 100|30 20 100")]
    [InlineData(1, 1, "", "return A;", "10 10 100|10 10 100|10 10 100")]
    public void TextureValue_OneAndTwoDimensions(int width, int height, string size, string color, string expected)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", ValueEffect(width, height, $"float4 A{size} : TEXTUREVALUE < string TextureName = \"Map\"; >;", color));
        Assert.Equal(["0 0 0", "0 0 0", "0 0 0"], scene.Render(Six[..3]));
        Assert.Equal(expected.Split('|'), scene.Render(Six[..3]));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>As a sampler gives it: floats as they are, and 1 for what the format does not have.</summary>
    [Fact]
    public void TextureValue_OfOtherFormats()
    {
        using var scene = new FxScene(gpu);
        const string declaration = "float4 A[2] : TEXTUREVALUE < string TextureName = \"Map\"; >;";
        scene.Add("a.pmx", ValueEffect(2, 1, declaration, "return float4(A[1].r * 5, A[1].g / 2, A[1].b, 1);", "R32F"));
        scene.Render();
        Assert.Equal(["100 128 255"], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>In a vertex shader any element can be asked for, and an array can be longer than what fits on a small stack.</summary>
    [Fact]
    public void TextureValue_ManyInAVertexShader()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", ValueEffect(10, 20, "float4 A[200] : TEXTUREVALUE < string TextureName = \"Map\"; >;", "return 0;") + $$"""
            void pick(float4 p : POSITION, int index : _INDEX, out float4 o : POSITION, out float4 c : TEXCOORD0) { o = p; c = A[floor(index / 4 + 0.01) * 30 + 9]; }
            float4 picked(float4 c : TEXCOORD0) : COLOR0 { return c; }
            """, materials: 6);
        scene.Files.Write("0.fx", File.ReadAllText(Path.Combine(scene.Files.Folder, "0.fx")).Replace(Pass("columns()"), Pass("picked()", "pick()")));
        scene.Render();
        Assert.Equal(Colors((100, 10, 100), (100, 40, 100), (100, 70, 100), (100, 100, 100), (100, 130, 100), (100, 160, 100)), scene.Render(Six));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void TextureValue_OfAFile()
    {
        using var scene = new FxScene(gpu);
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "v.dds"), CompressedTextureTests.Dds("28", 2, 1, 1, [1, 2, 3, 255, 4, 5, 6, 255]));
        scene.Add("a.pmx", $$"""
            {{Vs}}
            texture2D Picture < string ResourceName = "v.dds"; >;
            float4 A[1][2] : TEXTUREVALUE < string TextureName = "Picture"; >;
            float4 color(float n) { return n < 3 ? A[0][0] : A[0][1]; }
            {{Columns}}{{Techniques("columns()")}}
            """);
        Assert.Equal(["1 2 3", "4 5 6"], scene.Render(0.1f, 0.9f));
        Assert.Empty(scene.Renderer.Warnings);

        // It cannot change, so it is asked for once.
        Assert.Equal(1, scene.Renderer.Values.Readings);
        scene.Render();
        Assert.Equal(1, scene.Renderer.Values.Readings);
        gpu.CheckDebugLayer();
    }

    /// <summary>The effect goes on with the values of its file, and the user hears why.</summary>
    [Theory]
    [InlineData(3, 2, "float4 A[3][2]", "Map", "3x2")]
    [InlineData(3, 2, "float4 A[5]", "Map", "3x2")]
    [InlineData(1, 1, "float A[1]", "Map", "float4")]
    [InlineData(1, 1, "float4 A[1]", "Nothing", "Nothing")]
    [InlineData(1, 1, "float4 A[1]", "", "TextureName")]
    public void TextureValue_WrongSize_Tells(int width, int height, string array, string texture, string reason)
    {
        using var scene = new FxScene(gpu);
        var note = texture.Length == 0 ? "" : $"< string TextureName = \"{texture}\"; >";
        var numbers = string.Join(", ", Enumerable.Repeat("0.2", array.StartsWith("float4", StringComparison.Ordinal) ? 4 * (array.Contains("[3][2]") ? 6 : array.Contains("[5]") ? 5 : 1) : 1));
        scene.Add("a.pmx", ValueEffect(width, height, $"{array} : TEXTUREVALUE {note} = {{ {numbers} }};", array.Contains("[3][2]") ? "return float4(A[0][1].rgb, 1);" : "return float4(A[0].xxx, 1);"));
        scene.Render();
        Assert.Equal(["51 51 51"], scene.Render());
        var warning = Assert.Single(scene.Renderer.Warnings);
        Assert.Contains("「A」", warning);
        Assert.Contains(reason, warning);
        gpu.CheckDebugLayer();
    }

    /// <summary>What is drawn in the middle of a frame is seen in the next one, also in the passes that come after it.</summary>
    [Fact]
    public void TextureValue_IsFromTheStartOfTheFrame()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", ValueEffect(1, 1, "float4 A[1] : TEXTUREVALUE < string TextureName = \"Map\"; >;", "return A[0];", "A32B32G32R32F", "Now")
            .Replace("\"Pass=Show; RenderColorTarget0=Map; Pass=Fill; RenderColorTarget0=;\"", "\"RenderColorTarget0=Map; Pass=Fill; RenderColorTarget0=; Pass=Show;\""));
        var frame = scene.Frame();
        foreach (var (now, seen) in new[] { (50, 0), (90, 50), (20, 90), (20, 20) })
        {
            var pixels = gpu.Gpu.ReadBack(scene.Renderer.Render(frame.With(frame.Camera, frame.Width, frame.Height, now, 0)));
            Assert.Equal(seen, pixels[((8 * 32) + 16) * 4]);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>Who has no such values does not wait for the graphics card, nor who only declares them.</summary>
    [Fact]
    public void TextureValue_CostsNothingWithoutAUser()
    {
        using var scene = new FxScene(gpu);
        var state = scene.Add("a.pmx", ValueEffect(1, 1, "float4 A[1] : TEXTUREVALUE < string TextureName = \"Map\"; >;", "return 1;"));
        scene.Render();
        scene.Render();
        Assert.Equal((0, 0), (scene.Renderer.Values.Readings, scene.Renderer.Values.Count));

        // With one that reads them, and without it again.
        var plain = state.Effects;
        state.Effects = [];
        scene.Assign(state, "main", "reads.fx", ValueEffect(1, 1, "float4 A[1] : TEXTUREVALUE < string TextureName = \"Map\"; >;", "return A[0];"));
        scene.Render();
        scene.Render();
        Assert.Equal((2, 1), (scene.Renderer.Values.Readings, scene.Renderer.Values.Count));
        state.Effects = plain;
        scene.Render();
        Assert.Equal((2, 0), (scene.Renderer.Values.Readings, scene.Renderer.Values.Count));
        gpu.CheckDebugLayer();
    }

    /// <summary>The file is saved while somebody looks: another size of the array and the texture, then one that does not fit.</summary>
    [Fact]
    public void TextureValue_AfterTheFileChanged()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", ValueEffect(1, 2, Array(2), "return A[1];"));
        scene.Render();
        Assert.Equal(["10 20 100"], scene.Render());
        Write(ValueEffect(1, 3, Array(3), "return A[2];"));
        scene.Render();
        Assert.Equal(["10 30 100"], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        Write(ValueEffect(1, 3, Array(2), "return A[1];"));
        scene.Render();
        Assert.Equal(["0 0 0"], scene.Render());
        Assert.Contains("1x3", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();

        static string Array(int count) => $"float4 A[{count}] : TEXTUREVALUE < string TextureName = \"Map\"; >;";

        void Write(string text)
        {
            scene.Files.Write("0.fx", text);
            scene.Renderer.LookForChanges();
        }
    }

    // ---- the mouse

    private const string MouseEffect = """
        float4 L : LEFTMOUSEDOWN;
        float4 M : MIDDLEMOUSEDOWN;
        float4 R : RIGHTMOUSEDOWN;
        float2 P : MOUSEPOSITION;
        float4 color(float n)
        {
          if (n == 3) return float4(P * 0.4 + 0.5, 0, 1);
          float4 b = n == 0 ? L : n == 1 ? M : R;
          return float4(b.xy * 0.4 + 0.5, b.z * 0.4 + b.w * 0.05, 1);
        }

        """;

    private static string MouseColor(float x, float y, bool isDown, float time) =>
        FormattableString.Invariant($"{Byte((x * 0.4f) + 0.5f)} {Byte((y * 0.4f) + 0.5f)} {Byte((isDown ? 0.4f : 0) + (time * 0.05f))}");

    private static int Byte(float value) => (int)MathF.Floor((value * 255) + 0.5f);

    private static void AssertClose(string[] expected, string[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        foreach (var (e, a) in expected.Zip(actual))
        {
            Assert.True(e.Split(' ').Zip(a.Split(' ')).All(pair => Math.Abs(int.Parse(pair.First) - int.Parse(pair.Second)) <= 1), $"{string.Join('|', expected)} / {string.Join('|', actual)}");
        }
    }

    [Fact]
    public void Mouse_ThreeButtons()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Vs + MouseEffect + Columns + Techniques("columns()"));
        AssertClose([MouseColor(0, 0, false, 0), MouseColor(0, 0, false, 0), MouseColor(0, 0, false, 0)], scene.Render(Six[..3]));
        Assert.Empty(scene.Renderer.Warnings);

        var frame = scene.Frame();
        frame.Mouse = new MouseState(
            new Vector2(0.25f, -1), new MouseButton(new Vector2(-1, 0.5f), true, 2), new MouseButton(new Vector2(0.5f, 1), false, 4), new MouseButton(new Vector2(1, -0.5f), true, 6));
        var pixels = gpu.Gpu.ReadBack(scene.Renderer.Render(frame));
        AssertClose(
            [MouseColor(-1, 0.5f, true, 2), MouseColor(0.5f, 1, false, 4), MouseColor(1, -0.5f, true, 6), MouseColor(0.25f, -1, false, 0)],
            [.. Six[..4].Select(place => ((8 * 32) + (int)(place * 32)) * 4).Select(at => $"{pixels[at + 2]} {pixels[at + 1]} {pixels[at]}")]);
        gpu.CheckDebugLayer();
    }

    /// <summary>The place where a button was pressed stays, and so does the time of it, until it is pressed again.</summary>
    [Fact]
    public void Mouse_ComesFromTheWindow()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Vs + MouseEffect + Columns.Replace("6 / 32", "6 / Size.x").Replace("float4 columns", "float2 Size : VIEWPORTPIXELSIZE;\nfloat4 columns") + Techniques("columns()"));
        var time = 0f;
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame(), () => Volatile.Read(ref time));
        window.Resize(400, 200);
        Volatile.Write(ref time, 2);
        window.SendToPicture((Move, 0, 100, 50), (LeftDown, 1, 100, 50), (Move, 1, 300, 150));
        Check((Move, 1, 300, 150), MouseColor(-0.5f, 0.5f, true, 2), MouseColor(0, 0, false, 0), MouseColor(0, 0, false, 0), MouseColor(0.5f, -0.5f, false, 0));
        Volatile.Write(ref time, 3);
        window.SendToPicture((LeftUp, 0, 300, 150), (MiddleDown, 16, 200, 0));
        Check((Move, 16, 200, 0), MouseColor(-0.5f, 0.5f, false, 2), MouseColor(0, 1, true, 3), MouseColor(0, 0, false, 0), MouseColor(0, 1, false, 0));
        Volatile.Write(ref time, 5);

        // Shorter than a picture: it is not down in any of them, but it was.
        window.SendToPicture((MiddleUp, 0, 200, 0), (RightDown, 2, 0, 200), (RightUp, 0, 0, 200));
        Check((Move, 0, 0, 200), MouseColor(-0.5f, 0.5f, false, 2), MouseColor(0, 1, false, 3), MouseColor(-1, -1, false, 5), MouseColor(-1, -1, false, 0));
        window.Close();
        gpu.CheckDebugLayer();

        // While a button is held Windows also tells the window where the real mouse is, far outside. Then the place is given again; the buttons stay as they are.
        void Check((int Message, int W, int X, int Y) last, params string[] expected)
        {
            for (var attempt = 1; ; attempt++)
            {
                var picture = window.Next();
                string[] actual = [.. Six[..4].Select(place => ((picture.Height / 2 * picture.Width) + (int)(place * picture.Width)) * 4)
                    .Select(at => $"{picture.Rgba[at]} {picture.Rgba[at + 1]} {picture.Rgba[at + 2]}")];
                if (attempt == 10 || actual[3] == expected[3])
                {
                    AssertClose(expected, actual);
                    return;
                }

                window.SendToPicture(last);
            }
        }
    }

    /// <summary>Also a picture that is written while the button is held in the window of a project.</summary>
    [Fact]
    public async Task Mouse_InFilms_IsStill()
    {
        using var folder = new TempFolder();
        var effect = Vs + MouseEffect + $$"""
            float4 shown() : COLOR0 { return float4(L.xy * 0.4 + 0.6, L.z, 1); }
            technique T < string Script = "Pass=P;"; > { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; CullMode = NONE; {{Pass("shown()")}} } }
            technique S < string MMDPass = "object_ss"; string Script = "Pass=P;"; > { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; CullMode = NONE; {{Pass("shown()")}} } }
            """;
        var file = ProjectPlayTests.Write(folder, "a", effect, hasSound: false);
        var screen = new Screen(gpu.Gpu);
        using (var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute()))
        {
            var cancel = TestContext.Current.CancellationToken;
            Assert.Equal(new OpeningResult(Opening.Done), await session.Open(file, folder.Path).WaitAsync(Patience, cancel));
            session.Mouse.Press(System.Windows.Forms.MouseButtons.Left, new System.Drawing.Point(48, 16), new System.Drawing.Size(64, 64));
            Assert.True(SpinWait.SpinUntil(() => screen.Last is { } last && last.StartsWith("204 ", StringComparison.Ordinal), Patience), screen.Last);
            Assert.Equal("204 204 255", screen.Last);
            Assert.Equal("153 153 0", MiddleOf((await session.Picture().WaitAsync(Patience, cancel))!.Image));
            Assert.Equal("204 204 255", screen.Last);
        }

        // Without any window.
        using var renderer = new FrameRenderer(gpu.Gpu);
        var player = new Physics.ProjectPlayer(ProjectFile.Open(file, folder.Path)) { Size = (64, 64) };
        Assert.Equal("153 153 0", MiddleOf(gpu.Gpu.ReadImage(renderer.Render(player.Evaluate(0, false)))));
        gpu.CheckDebugLayer();
    }

    private static string MiddleOf(Image image)
    {
        var at = ((image.Height / 2 * image.Width) + (image.Width / 2)) * 4;
        return $"{image.Rgba[at]} {image.Rgba[at + 1]} {image.Rgba[at + 2]}";
    }

    private sealed class Screen(Gpu gpu) : IPlayerScreen
    {
        public volatile string? Last;

        public System.Drawing.Size? WaitForTurn()
        {
            Thread.Sleep(2);
            return new System.Drawing.Size(64, 64);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay) => Last = MiddleOf(gpu.ReadImage(renderer.Render(state)));

        public void Dispose()
        {
        }
    }

    // ---- cubes and volumes

    private static readonly (int R, int G, int B)[] SideColors = [(250, 0, 0), (0, 240, 0), (0, 0, 230), (220, 210, 0), (0, 200, 190), (180, 0, 170)];

    /// <summary>As many pixels of one colour, as DXGI 28 has them.</summary>
    private static byte[] Solid((int R, int G, int B) color, int count) => [.. Enumerable.Repeat(new[] { (byte)color.R, (byte)color.G, (byte)color.B, (byte)255 }, count).SelectMany(pixel => pixel)];

    /// <summary>A block of DXT1 with one colour.</summary>
    private static byte[] Block((int R, int G, int B) color)
    {
        var block = new byte[8];
        var packed = (ushort)((color.R >> 3 << 11) | (color.G >> 2 << 5) | (color.B >> 3));
        BinaryPrimitives.WriteUInt16LittleEndian(block, packed);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), packed);
        return block;
    }

    private static byte[] Cube(int levels = 1, int side = 2) =>
        CompressedTextureTests.Dds("28", side, side, levels, [.. SideColors.SelectMany(color => Enumerable.Range(0, levels).SelectMany(level => Solid(Darker(color, level), Math.Max(side >> level, 1) * Math.Max(side >> level, 1))))], misc: 4);

    private static (int, int, int) Darker((int R, int G, int B) color, int level) => (color.R >> level, color.G >> level, color.B >> level);

    private static string CubeEffect(string file = "c.dds", string type = "textureCUBE Env", string notes = "", string sample = "texCUBE(EnvSampler, way(n))") => $$"""
        {{Vs}}
        {{type}} < string ResourceName = "{{file}}"; {{notes}} >;
        samplerCUBE EnvSampler = sampler_state { texture = <Env>; MinFilter = POINT; MagFilter = POINT; MipFilter = POINT; };
        float3 way(float n)
        {
          float s = n % 2 < 0.5 ? 1 : -1;
          return n < 2 ? float3(s, 0.1, 0.2) : n < 4 ? float3(0.1, s, 0.2) : float3(0.1, 0.2, s);
        }
        float4 color(float n) { return float4({{sample}}.rgb, 1); }
        {{Columns}}{{Techniques("columns()")}}
        """;

    [Theory]
    [InlineData("textureCUBE Env", "")]
    [InlineData("texture Env", "string ResourceType = \"CUBE\";")]
    public void Cube_SixSides(string type, string notes)
    {
        using var scene = new FxScene(gpu);
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "c.dds"), Cube());
        scene.Add("a.pmx", CubeEffect(type: type, notes: notes));
        Assert.Equal(Colors(SideColors), scene.Render(Six));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>The smaller levels of the file, those that are missing in it, and blocks for which they have to be made.</summary>
    [Fact]
    public void Cube_SmallerLevels()
    {
        using var scene = new FxScene(gpu);
        const string second = "texCUBElod(EnvSampler, float4(way(n), 1))";
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "c.dds"), Cube(levels: 2));
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "one.dds"), Cube());
        var plain = SideColors.Select(color => (color.R >> 3 << 3, color.G >> 2 << 2, color.B >> 3 << 3)).ToArray();
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "blocks.dds"), CompressedTextureTests.Dds("DXT1", 4, 4, 1, [.. SideColors.SelectMany(Block)], 0xFE00));
        var state = scene.Add("a.pmx", CubeEffect(sample: second));
        Assert.Equal(Colors([.. SideColors.Select(color => Darker(color, 1))]), scene.Render(Six));
        Use("made.fx", CubeEffect("one.dds", sample: second));
        Assert.Equal(Colors(SideColors), scene.Render(Six));
        Use("blocks.fx", CubeEffect("blocks.dds", sample: second));
        AssertNear(Colors(plain), scene.Render(Six));
        Use("blocks1.fx", CubeEffect("blocks.dds", notes: "int Miplevels = 1;"));
        AssertNear(Colors(plain), scene.Render(Six));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();

        void Use(string file, string effect)
        {
            state.Effects = [];
            scene.Assign(state, "main", file, effect);
        }
    }

    /// <summary>Blocks keep fewer bits.</summary>
    private static void AssertNear(string[] expected, string[] actual) => Assert.All(
        expected.Zip(actual), pair => Assert.True(pair.First.Split(' ').Zip(pair.Second.Split(' ')).All(n => Math.Abs(int.Parse(n.First) - int.Parse(n.Second)) <= 8), $"{pair}"));

    private static string VolumeEffect(string file = "v.dds", string type = "texture3D Box", string notes = "int Miplevels = 1;", string sample = "tex3D(BoxSampler, float3(0.5, 0.5, (n + 0.5) / 6))") => $$"""
        {{Vs}}
        {{type}} < string ResourceName = "{{file}}"; {{notes}} >;
        sampler3D BoxSampler = sampler_state { texture = <Box>; MinFilter = POINT; MagFilter = POINT; MipFilter = POINT; };
        float4 color(float n) { return float4({{sample}}.rgb, 1); }
        {{Columns}}{{Techniques("columns()")}}
        """;

    [Theory]
    [InlineData("texture3D Box", "int Miplevels = 1;")]
    [InlineData("texture Box", "string ResourceType = \"3D\";")]
    public void Volume_Slices(string type, string notes)
    {
        using var scene = new FxScene(gpu);
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "v.dds"), CompressedTextureTests.Dds("28", 2, 2, 1, [.. SideColors.SelectMany(color => Solid(color, 4))], 0x200000, 6, 4));
        scene.Add("a.pmx", VolumeEffect(type: type, notes: notes));
        Assert.Equal(Colors(SideColors), scene.Render(Six));

        // Its size is no power of two.
        Assert.DoesNotContain(scene.Renderer.Warnings, warning => warning.Contains("最初") || warning.Contains("対応"));
        gpu.CheckDebugLayer();
    }

    /// <summary>Two layers become one, whether the file has it, it is made, or the layers are blocks that have to be unpacked.</summary>
    [Fact]
    public void Volume_SmallerLevels()
    {
        using var scene = new FxScene(gpu);
        const string second = "tex3Dlod(BoxSampler, float4(0.5, 0.5, n < 3 ? 0.25 : 0.75, 1))";
        (int, int, int)[] layers = [(0, 80, 200), (40, 120, 200), (80, 0, 16), (160, 0, 48)];
        var first = layers.SelectMany(color => Solid(color, 16)).ToArray();
        Write("one.dds", CompressedTextureTests.Dds("28", 4, 4, 1, first, 0x200000, 4, 4));
        Write("two.dds", CompressedTextureTests.Dds("28", 4, 4, 2, [.. first, .. Solid((1, 2, 3), 4), .. Solid((4, 5, 6), 4)], 0x200000, 4, 4));
        Write("blocks.dds", CompressedTextureTests.Dds("DXT1", 4, 4, 1, [.. layers.SelectMany(Block)], 0x200000, 4));
        var state = scene.Add("a.pmx", VolumeEffect("one.dds", notes: "", sample: second));
        Assert.Equal(Colors((20, 100, 200), (120, 0, 32)), scene.Render(0.1f, 0.9f));
        Use("two.fx", VolumeEffect("two.dds", notes: "", sample: second));
        Assert.Equal(Colors((1, 2, 3), (4, 5, 6)), scene.Render(0.1f, 0.9f));
        Use("blocks.fx", VolumeEffect("blocks.dds", notes: "", sample: second));
        AssertNear(Colors((20, 100, 200), (120, 0, 32)), scene.Render(0.1f, 0.9f));
        Use("plain.fx", VolumeEffect("blocks.dds", sample: "tex3D(BoxSampler, float3(0.5, 0.5, n < 3 ? 0.4 : 0.9))"));
        AssertNear(Colors(layers[1], layers[3]), scene.Render(0.1f, 0.9f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();

        void Write(string name, byte[] data) => File.WriteAllBytes(Path.Combine(scene.Files.Folder, name), data);

        void Use(string file, string effect)
        {
            state.Effects = [];
            scene.Assign(state, "main", file, effect);
        }
    }

    /// <summary>Broken files, and files of another kind: the texture reads as nothing, the effect goes on, and the user hears why.</summary>
    [Theory]
    [InlineData(true, "cut", "足りません")]
    [InlineData(true, "volume", "キューブ")]
    [InlineData(true, "png", "キューブ")]
    [InlineData(true, "sides", "そろって")]
    [InlineData(true, "head", "DDS")]
    [InlineData(true, "missing", "ありません")]
    [InlineData(false, "cut", "足りません")]
    [InlineData(false, "cube", "3D")]
    [InlineData(false, "png", "3D")]
    [InlineData(false, "deep", "足りません")]
    [InlineData(false, "head", "DDS")]
    public void Solid_BadFiles_AreSaid(bool isCube, string kind, string reason)
    {
        using var scene = new FxScene(gpu);
        var volume = CompressedTextureTests.Dds("28", 2, 2, 1, [.. SideColors.SelectMany(color => Solid(color, 4))], 0x200000, 6, 4);
        var good = isCube ? Cube() : volume;
        var bytes = kind switch
        {
            "cut" => good[..^1],
            "volume" => volume,
            "cube" => Cube(),
            "sides" => CompressedTextureTests.Dds("DXT1", 4, 4, 1, new byte[4096], 0x0A00),
            "deep" => CompressedTextureTests.Dds("28", 2, 2, 1, new byte[64], 0x200000, 2048, 4),
            "head" => good[..100],
            "png" => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "toon01.png")),
            _ => null,
        };
        var file = Path.Combine(scene.Files.Folder, "bad.dds");
        if (bytes is not null)
        {
            File.WriteAllBytes(file, bytes);
        }

        scene.Add("a.pmx", isCube ? CubeEffect("bad.dds") : VolumeEffect("bad.dds"));
        Assert.Equal(["0 0 0"], scene.Render());
        Assert.Contains(reason, Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>A sampler of another kind than what it reads, which Direct3D 12 must not get: a target, the picture of a material, and nothing at all.</summary>
    [Theory]
    [InlineData("texture Env : RENDERCOLORTARGET < int Width = 4; int Height = 4; >;")]
    [InlineData("texture Env : MATERIALTEXTURE;")]
    [InlineData("texture Env;")]
    public void Solid_OtherKinds_ReadAsNothing(string declaration)
    {
        using var scene = new FxScene(gpu);
        var picture = scene.Files.Folder + @"\p.png";
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "toon01.png"), picture);
        scene.Add("a.pmx", CubeEffect().Replace("textureCUBE Env < string ResourceName = \"c.dds\";  >;", declaration), change: model =>
        {
            (model.Textures, model.TexturePaths) = (["p.png"], [picture]);
            model.Materials[0].TextureIndex = 0;
        });
        Assert.Equal(["0 0 0"], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>They go with their effect like any other picture, are read again when their file changes, and stay as they were when it is broken.</summary>
    [Fact]
    public void Solid_LeavesWithItsEffect()
    {
        using var scene = new FxScene(gpu);
        var file = Path.Combine(scene.Files.Folder, "c.dds");
        File.WriteAllBytes(file, Cube());
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "v.dds"), CompressedTextureTests.Dds("28", 2, 2, 1, [.. SideColors.SelectMany(color => Solid(color, 4))], 0x200000, 6, 4));
        var cube = scene.Add("a.pmx", CubeEffect(), right: 0);
        var volume = scene.Add("b.pmx", VolumeEffect(), left: 0);
        var usual = scene.Renderer.Textures.Count;
        var (cubes, volumes) = (cube.Effects, volume.Effects);
        for (var i = 0; i < 2; i++)
        {
            (cube.Effects, volume.Effects) = (cubes, volumes);
            Assert.Equal(Colors(SideColors[0], SideColors[5]), scene.Render(Six[0], Six[5]));
            Assert.Equal(usual + 2, scene.Renderer.Textures.Count);
            volume.Effects = [];
            scene.Render();
            Assert.Equal(usual + 1, scene.Renderer.Textures.Count);
            cube.Effects = [];
            scene.Render();
            Assert.Equal(usual, scene.Renderer.Textures.Count);
        }

        cube.Effects = cubes;
        scene.Render();
        File.WriteAllBytes(file, CompressedTextureTests.Dds("28", 1, 1, 1, [.. SideColors.Reverse().SelectMany(color => Solid(color, 1))], misc: 4));
        Look();
        Assert.Equal(Colors(SideColors[5]), scene.Render(Six[0]));
        File.WriteAllBytes(file, Cube()[..^5]);
        Look();
        Assert.Equal(Colors(SideColors[5]), scene.Render(Six[0]));
        Assert.Contains(scene.Renderer.Warnings, warning => warning.Contains("前の絵のまま"));
        Assert.Equal(usual + 1, scene.Renderer.Textures.Count);
        gpu.CheckDebugLayer();

        // A picture counts as changed when it has stayed the same from one look to the next.
        void Look()
        {
            scene.Renderer.LookForChanges();
            scene.Renderer.LookForChanges();
        }
    }

    /// <summary>The memory itself, asked of Windows: a cube and a volume of 32 MB each come and go.</summary>
    [Fact]
    public void Solid_FreesTheMemoryOfTheCard()
    {
        using var scene = new FxScene(gpu);
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "c.dds"), CompressedTextureTests.Dds("28", 1024, 1024, 1, new byte[6 * 4 << 20], misc: 4));
        File.WriteAllBytes(Path.Combine(scene.Files.Folder, "v.dds"), CompressedTextureTests.Dds("28", 256, 256, 1, new byte[128 * 4 << 16], 0x200000, 128, 4));
        var cube = scene.Add("a.pmx", CubeEffect(), right: 0);
        var volume = scene.Add("b.pmx", VolumeEffect(notes: ""), left: 0);
        var (cubes, volumes) = (cube.Effects, volume.Effects);
        (cube.Effects, volume.Effects) = ([], []);
        var without = Memory();
        for (var i = 0; i < 3; i++)
        {
            (cube.Effects, volume.Effects) = (cubes, volumes);
            Assert.True(Memory() > without + (50 << 20));
            (cube.Effects, volume.Effects) = ([], []);
            Assert.True(Memory() < without + (20 << 20), $"{without} {Memory()}");
        }

        gpu.CheckDebugLayer();

        long Memory()
        {
            scene.Render();
            scene.Render();
            gpu.Gpu.Flush();
            scene.Render();
            return gpu.Gpu.VideoMemory;
        }
    }

    /// <summary>All of it once more with another device, as after the card was lost, and with memory that is not empty at first.</summary>
    [Fact]
    public void Everything_OnAnotherDevice()
    {
        using var files = new FxFiles();
        File.WriteAllBytes(Path.Combine(files.Folder, "c.dds"), Cube());
        File.WriteAllBytes(Path.Combine(files.Folder, "v.dds"), CompressedTextureTests.Dds("28", 2, 2, 1, [.. SideColors.SelectMany(color => Solid(color, 4))], 0x200000, 6, 4));
        File.WriteAllBytes(Path.Combine(files.Folder, "x.dds"), CompressedTextureTests.Dds("88", 2, 2, 1, [.. SideColors.SelectMany(color => Solid((color.B, color.G, color.R), 4))], 0x200000, 6, 4));
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx");
        scene.Objects[0].Effects = [new EffectAssignment("main", files.Write("all.fx", CubeEffect().Replace(Columns, "").Replace(Techniques("columns()"), "") + $$"""
            texture3D Box < string ResourceName = "v.dds"; >;
            sampler3D BoxSampler = sampler_state { texture = <Box>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
            texture3D Other < string ResourceName = "x.dds"; >;
            sampler3D OtherSampler = sampler_state { texture = <Other>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
            texture2D Map : RENDERCOLORTARGET < int Width = 1; int Height = 1; int Miplevels = 1; >;
            float4 A[1] : TEXTUREVALUE < string TextureName = "Map"; >;
            float4 fill() : COLOR0 { return float4(9, 8, 7, 255) / 255; }
            float4 all(float2 at : VPOS) : COLOR0
            {
              float n = floor((at.x + 0.5) * 6 / 32);
              return n < 2 ? A[0] : n < 3 ? texCUBE(EnvSampler, float3(0, 1, 0)) : n < 4 ? tex3D(OtherSampler, float3(0.5, 0.5, 0.6)) : tex3D(BoxSampler, float3(0.5, 0.5, 0.9));
            }
            technique T < string Script = "RenderColorTarget0=Map; Pass=Fill; RenderColorTarget0=; Pass=Show;"; > {
              pass Fill < string Script = "Draw=Buffer;"; > { ZEnable = false; CullMode = NONE; AlphaBlendEnable = false; {{Pass("fill()")}} }
              pass Show { {{Pass("all()")}} }
            }
            """), null)];
        string[] expected = Colors((9, 8, 7), SideColors[2], SideColors[3], SideColors[5]);
        Assert.Equal(expected, Draw(gpu.Gpu));
        using (var other = Gpu.Create(debug: gpu.Gpu.DebugActive, warp: true))
        {
            Assert.Equal(expected, Draw(other));
            Assert.Empty(other.DebugErrors);
        }

        gpu.Gpu.Garbage = () => 0.4f;
        try
        {
            Assert.Equal(expected, Draw(gpu.Gpu));
        }
        finally
        {
            gpu.Gpu.Garbage = null;
        }

        gpu.CheckDebugLayer();

        string[] Draw(Gpu own)
        {
            using var renderer = new FrameRenderer(own, files.Cache);
            renderer.Render(scene.Frame());
            var pixels = own.ReadBack(renderer.Render(scene.Frame()));
            return [.. new[] { Six[0], Six[2], Six[3], Six[5] }.Select(place => ((8 * 32) + (int)(place * 32)) * 4).Select(at => $"{pixels[at + 2]} {pixels[at + 1]} {pixels[at]}")];
        }
    }

    // ---- 加算合成 and モデル半透明化

    [Theory]
    [InlineData("opadd", false, 1, "0 0 0")]
    [InlineData("opadd", true, 1, "255 0 0")]
    [InlineData("transp", false, 1, "0 0 0")]
    [InlineData("transp", false, 0.5f, "255 0 0")]
    [InlineData("transp", false, 0.5f, "0 0 0", "a.x")]
    public void Flags_OfTheObject(string name, bool isAdditive, float opacity, string expected, string file = "a.pmx")
    {
        using var scene = new FxScene(gpu);
        scene.Add(file, $"{Vs}bool {name};\nfloat4 ps() : COLOR0 {{ return float4({name} ? 1 : 0, 0, 0, 1); }}\n{Techniques("ps()")}").IsAdditive = isAdditive;
        var frame = scene.Frame();
        var state = new FrameState { Camera = frame.Camera, Light = frame.Light, Objects = frame.Objects, Width = frame.Width, Height = frame.Height, ModelOpacity = opacity };
        Assert.Equal(expected, MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(state))));
        gpu.CheckDebugLayer();
    }

    /// <summary>What MMD gives to its own shader by these names, and effects read because of the material morphs. The last number of the second one is the power.</summary>
    [Theory]
    [InlineData("a.pmx", "EgColor", "0.45, 0.6, 1, 0.5")]
    [InlineData("a.x", "EgColor", "0.42, 0.54, 1, 0.5")]
    [InlineData("a.pmx", "SpcColor", "0.05, 0.1, 0.4, 120")]
    [InlineData("a.x", "SpcColor", "0.005, 0.01, 0.04, 120")]
    public void Colors_ByNameAlone(string file, string name, string expected)
    {
        using var scene = new FxScene(gpu) { LightColor = new Vector3(0.5f, 0.5f, 1) };
        scene.Add(file, $"{Vs}float4 {name};\nfloat4 ps() : COLOR0 {{ return all(abs({name} - float4({expected})) < 0.001) ? 1 : float4(1, 0, 0, 1); }}\n{Techniques("ps()")}").Materials[0] = new MaterialState
        {
            Diffuse = new Vector4(0.1f, 0.2f, 0.9f, 0.5f), Ambient = new Vector3(0.4f, 0.5f, 0.6f), Specular = new Vector3(0.1f, 0.2f, 0.4f), SpecularPower = 120,
        };
        scene.Render();
        Assert.NotEqual("255 0 0", MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()))));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Recorded (probe_ld, probe_la, probe_ls, probe_ms, probe_lw, probe_mw): MMD gives a model no diffuse light and an accessory a white one; the ambient light of an accessory
    /// has 0.3 less, also below 0. An accessory has a tenth of its specular colour, and its ambient colour does not know the opacity of the panel. Nor does its diffuse colour while it has a
    /// shadow (tr_dea, tro_dea).
    /// </summary>
    [Theory]
    [InlineData("a.pmx", "DIFFUSE", "Light", "0, 0, 0, 1")]
    [InlineData("a.x", "DIFFUSE", "Light", "1, 1, 1, 1")]
    [InlineData("a.pmx", "AMBIENT", "Light", "0.5, 0.25, 1, 1")]
    [InlineData("a.x", "AMBIENT", "Light", "0.2, -0.05, 0.7, 1")]
    [InlineData("a.pmx", "SPECULAR", "Light", "0.5, 0.25, 1, 1")]
    [InlineData("a.x", "SPECULAR", "Light", "0.5, 0.25, 1, 1")]
    [InlineData("a.pmx", "SPECULAR", "Geometry", "0.1, 0.2, 0.4, 0")]
    [InlineData("a.x", "SPECULAR", "Geometry", "0.01, 0.02, 0.04, 1")]
    [InlineData("a.pmx", "AMBIENT", "Geometry", "0.1, 0.2, 0.9, 0.8")]
    [InlineData("a.x", "AMBIENT", "Geometry", "0.1, 0.2, 0.9, 0.8")]
    [InlineData("a.x", "DIFFUSE", "Geometry", "0.1, 0.2, 0.9, 0.4")]
    [InlineData("a.x", "DIFFUSE", "Geometry", "0.1, 0.2, 0.9, 0.8", ShadowMode.Mode1)]
    public void Colors_OfLightAndMaterial(string file, string semantic, string of, string expected, ShadowMode shadow = ShadowMode.Off)
    {
        using var scene = new FxScene(gpu) { LightColor = new Vector3(0.5f, 0.25f, 1), Shadow = shadow };
        var thing = scene.Add(file, $$"""
            {{Vs}}float4 X : {{semantic}} < string Object = "{{of}}"; >;
            float4 ps() : COLOR0 { return all(abs(X - float4({{expected}})) < 0.001) ? float4(0, 1, 0, 1) : float4(1, 0, 0, 1); }
            {{Techniques("ps()").Replace("pass P {", "pass P { AlphaBlendEnable = FALSE;")}}
            """);
        thing.Materials[0] = new MaterialState { Diffuse = new Vector4(0.1f, 0.2f, 0.9f, 0.8f), Ambient = new Vector3(0.4f, 0.5f, 0.6f), Specular = new Vector3(0.1f, 0.2f, 0.4f), SpecularPower = 5 };
        if (file == "a.x")
        {
            thing.Panel = new AccessoryValues(true, default, default, 1, 0.5f, shadow != ShadowMode.Off, default, Matrix4x4.Identity);
        }

        scene.Render();
        Assert.Equal("0 255 0", MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()))));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// A pass the script never names is never drawn, so it may be one that no compiler takes: the "Clone" effects divide by a size that is 0 as long as their
    /// other way to draw is switched off. Without a script every pass is drawn.
    /// </summary>
    [Theory]
    [InlineData("string Script = \"Pass=Used;\";", "0 255 0")]
    [InlineData("string Script = \"Pass=used;\";", "0 255 0")]
    [InlineData("string Script = \"Pass=Used; Pass=Broken;\";", null)]
    [InlineData("string Script = \"Pass=Used; Pass=broken;\";", null)]
    [InlineData("", null)]
    public void Pass_ThatIsNeverDrawn_MayBeBroken(string script, string? expected)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}static float2 Endless = float2(0.5, 0.5) / 0;
            float4 good() : COLOR0 { return float4(0, 1, 0, 1); }
            float4 bad(float2 t : TEXCOORD0) : COLOR0 { return float4(t + Endless, 0, 1); }
            technique T < string MMDPass = "object"; {{script}} > { pass Used { {{Pass("good()")}} } pass Broken { {{Pass("bad()")}} } }
            """);
        scene.Render();
        var color = MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame())));
        if (expected is null)
        {
            Assert.NotEqual("0 255 0", color);
            Assert.Contains(scene.Renderer.Warnings, warning => warning.Contains("X4579"));
        }
        else
        {
            Assert.Equal(expected, color);
            Assert.Empty(scene.Renderer.Warnings);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>MMD draws the ground shadow with a material of its own, whatever the model has: with the light it gives the usual shadow in effects that calculate as full.fx does.</summary>
    [Theory]
    [InlineData("float4 X : DIFFUSE < string Object = \"Geometry\"; >;", "0, 0, 0, 0.5")]
    [InlineData("float4 X : DIFFUSE < string Object = \"Geometry\"; >;", "0, 0, 0, 0.7", "a.x")]
    [InlineData("float4 X : AMBIENT < string Object = \"Geometry\"; >;", "1, 1, 1, 1", "a.x")]
    [InlineData("float4 X : DIFFUSE < string Object = \"Light\"; >;", "0, 0, 0, 1", "a.x")]
    [InlineData("float4 X : AMBIENT < string Object = \"Light\"; >;", "1, 1, 1, 1", "a.x")]
    [InlineData("float4 X : AMBIENT < string Object = \"Geometry\"; >;", "1, 1, 1, 1")]
    [InlineData("float4 X : EMISSIVE < string Object = \"Geometry\"; >;", "0, 0, 0, 0")]
    [InlineData("float4 X : SPECULAR < string Object = \"Geometry\"; >;", "0, 0, 0, 1")]
    [InlineData("float4 EgColor; static float4 X = EgColor;", "0, 0, 0, 0.5")]
    [InlineData("float4 EgColor; static float4 X = EgColor;", "0, 0, 0, 0.7", "a.x")]
    [InlineData("float4 SpcColor; static float4 X = float4(SpcColor.rgb, 0);", "0, 0, 0, 0")]
    public void GroundShadow_HasItsOwnMaterial(string declaration, string expected, string file = "a.pmx")
    {
        using var scene = new FxScene(gpu) { GroundShadow = true };
        var thing = scene.Add(file, $$"""
            {{Vs}}{{declaration}}
            float4 ps() : COLOR0 { return all(abs(X - float4({{expected}})) < 0.001) ? float4(0, 1, 0, 1) : float4(1, 0, 0, 1); }
            technique T < string MMDPass = "object"; > { }
            technique S < string MMDPass = "shadow"; > { pass P { AlphaBlendEnable = FALSE; CullMode = NONE; {{Pass("ps()")}} } }
            """, change: model => model.Materials[0].Flags |= MaterialFlags.GroundShadow);
        thing.Materials[0] = new MaterialState
        {
            Diffuse = new Vector4(0.1f, 0.2f, 0.9f, 0.75f), Ambient = new Vector3(0.4f, 0.5f, 0.6f), Specular = new Vector3(0.1f, 0.2f, 0.4f), SpecularPower = 120,
        };
        if (file == "a.x")
        {
            thing.Panel = new AccessoryValues(true, default, default, 1, 1, true, default, Matrix4x4.Identity);
        }

        scene.Render();
        Assert.Equal("0 255 0", MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()))));
        gpu.CheckDebugLayer();
    }

    /// <summary>Only the corners of the triangles, one pixel each: effects write what belongs to a vertex into a texture that way.</summary>
    [Fact]
    public void FillMode_Point()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            float4 vs(float4 p : POSITION) : POSITION { return float4(p.xy / 2, p.zw); }
            float4 ps() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T { pass P { FillMode = POINT; CullMode = NONE; {{Pass("ps()")}} } }
            """);
        scene.Render();
        Assert.Empty(scene.Renderer.Warnings);
        var image = gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()));
        var red = Enumerable.Range(0, image.Width * image.Height).Where(i => image.Rgba[i * 4] == 255 && image.Rgba[(i * 4) + 1] == 0);
        Assert.Equal([(8, 4), (24, 4), (8, 12), (24, 12)], red.Select(i => (i % image.Width, i / image.Width)));
        gpu.CheckDebugLayer();
    }

    /// <summary>A triangle that shows its back gives no points either (recorded: PointDraw of BaseSet).</summary>
    [Theory]
    [InlineData("CCW", 4)]
    [InlineData("CW", 0)]
    public void FillMode_Point_IsCulled(string cull, int expected)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            float4 vs(float4 p : POSITION, out float2 t : TEXCOORD3) : POSITION { t = float2(1, 0); return float4(p.xy / 2, p.zw); }
            float4 ps(float2 t : TEXCOORD3) : COLOR0 { return float4(t, 0, 1); }
            technique T { pass P { FillMode = POINT; CullMode = {{cull}}; {{Pass("ps()")}} } }
            """);
        scene.Render();
        Assert.Empty(scene.Renderer.Warnings);
        var image = gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()));
        Assert.Equal(expected, Enumerable.Range(0, image.Width * image.Height).Count(i => image.Rgba[i * 4] == 255 && image.Rgba[(i * 4) + 1] == 0));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Recorded (thirds, line_4, wire_on): lines are one pixel wide, those of the menu too, and what is drawn after them keeps its smooth edges. On a graphics card (Radeon AI PRO R9700) that had none as soon as lines
    /// were the first on the screen.
    /// </summary>
    [Fact]
    public void FillMode_Wireframe_LeavesTheEdgesOfOthers()
    {
        using var scene = new FxScene(gpu, 64, 64) { Antialias = true };
        scene.Add("a.x", Slanted("float4(1, 0, 0, 1)", 0.1f, "FILLMODE = WIREFRAME;"));
        scene.Add("b.pmx", Slanted("float4(0, 1, 0, 1)", 0.5f, ""));
        scene.Render();
        Assert.Empty(scene.Renderer.Warnings);
        var image = gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()));
        var pixels = Enumerable.Range(0, image.Width * image.Height).Select(i => (Red: image.Rgba[i * 4], Green: image.Rgba[(i * 4) + 1])).ToArray();
        Assert.Contains(pixels, pixel => pixel.Green is > 0 and < 255);
        Assert.Contains(pixels, pixel => pixel.Red > 0);
        gpu.CheckDebugLayer();

        static string Slanted(string color, float z, string states) => $$"""
            float4 vs(float4 p : POSITION) : POSITION { return float4(p.x * 0.7 + p.y * 0.2, p.y * 0.6 - p.x * 0.1, {{FormattableString.Invariant($"{z}")}}, 1); }
            float4 ps() : COLOR0 { return {{color}}; }
            {{Techniques("ps()").Replace("pass P {", "pass P { CULLMODE = NONE; " + states)}}
            """;
    }

    /// <summary>Recorded (tex_t1, tex_s1, tex_a1): what a material lacks reads black and opaque. Effects that cut out by the alpha draw nothing otherwise.</summary>
    [Theory]
    [InlineData("MATERIALTEXTURE")]
    [InlineData("MATERIALSPHEREMAP")]
    public void Texture_ThatAMaterialLacks_IsBlackAndOpaque(string semantic)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}texture X : {{semantic}}; sampler S = sampler_state { texture = <X>; };
            float4 ps() : COLOR0 { return all(tex2D(S, 0.5) == float4(0, 0, 0, 1)) ? float4(0, 1, 0, 1) : float4(1, 0, 0, 1); }
            {{Techniques("ps()")}}
            """);
        scene.Render();
        Assert.Equal("0 255 0", MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()))));
        gpu.CheckDebugLayer();
    }

    /// <summary>Recorded (sel_UseTexture, tex_a1): while the screen is not captured, screen.bmp is no texture for an effect. What MMD draws itself is black there.</summary>
    [Fact]
    public void Screen_ThatIsNotCaptured_IsNoTexture()
    {
        using var scene = new FxScene(gpu);
        var a = scene.Add("a.x", $$"""
            {{Vs}}bool use_texture;
            float4 no() : COLOR0 { return float4(0, use_texture ? 0 : 1, 0, 1); }
            float4 yes() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string MMDPass = "object"; bool UseTexture = true; > { pass P { {{Pass("yes()")}} } }
            technique F < string MMDPass = "object"; bool UseTexture = false; > { pass P { {{Pass("no()")}} } }
            """, change: model => (model.Textures, model.TexturePaths, model.Materials[0].TextureIndex) = (["screen.bmp"], [null], 0));
        a.Panel = new AccessoryValues(true, default, default, 1, 1, true, default, Matrix4x4.Identity);
        scene.Render();
        Assert.Equal("0 255 0", MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()))));
    }

    /// <summary>
    /// What a sampler does not say is as MMD has left it: in check_luka and the others all three have the states below, but the first one those of the map of the self shadow while it is drawn (also in tex_a1), or of the toon of
    /// a model without self shadow.
    /// </summary>
    [Theory]
    [InlineData("a.pmx", ShadowMode.Mode1, D3D9Address.Clamp, D3D9Filter.Linear, D3D9Filter.None)]
    [InlineData("a.pmx", ShadowMode.Off, D3D9Address.Clamp, D3D9Filter.Anisotropic, D3D9Filter.Anisotropic)]
    [InlineData("a.x", ShadowMode.Off, D3D9Address.Wrap, D3D9Filter.Anisotropic, D3D9Filter.Anisotropic)]
    public void Sampler_KeepsWhatMmdHasSet(string file, ShadowMode shadow, D3D9Address address, D3D9Filter filter, D3D9Filter mip)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        scene.Add(file, $$"""
            {{Vs}}texture X : MATERIALTEXTURE;
            sampler A : register(s0) = sampler_state { texture = <X>; };
            sampler B : register(s1) = sampler_state { texture = <X>; ADDRESSV = MIRROR; MAGFILTER = POINT; };
            sampler C : register(s3) = sampler_state { texture = <X>; };
            float4 ps() : COLOR0 { return tex2D(A, 0.5) + tex2D(B, 0.5) + tex2D(C, 0.5); }
            {{Techniques("ps()")}}
            """);
        scene.Render();
        var samplers = scene.Renderer.Log.Draws.Last().Textures.ToDictionary(entry => entry.Register, entry => entry.Sampler);
        Assert.Equal((address, address, filter, filter, mip), (samplers[0].AddressU, samplers[0].AddressV, samplers[0].MagFilter, samplers[0].MinFilter, samplers[0].MipFilter));
        Assert.Equal((D3D9Address.Wrap, D3D9Address.Mirror, D3D9Filter.Point, D3D9Filter.Anisotropic), (samplers[1].AddressU, samplers[1].AddressV, samplers[1].MagFilter, samplers[1].MinFilter));
        Assert.Equal(SamplerStates.Default, samplers[3] with { MaxAnisotropy = null });
    }

    /// <summary>What a pixel shader gets that is alone in its pass (recorded: ps_t0 to ps_c1). Without a texture the others move up.</summary>
    [Theory]
    [InlineData("a.pmx", ShadowMode.Mode1, true, "TEXCOORD1", "x.z == 0 && x.w == 1")]
    [InlineData("a.pmx", ShadowMode.Mode1, true, "TEXCOORD2", "abs(x.z) > 0.9")]
    [InlineData("a.pmx", ShadowMode.Mode1, false, "TEXCOORD1", "abs(x.z) > 0.9")]
    [InlineData("a.pmx", ShadowMode.Mode1, false, "TEXCOORD3", "all(x == 0)")]
    [InlineData("a.pmx", ShadowMode.Mode1, false, "COLOR0", "all(x == 0)")]
    [InlineData("a.x", ShadowMode.Mode1, false, "COLOR0", "x.a == 1")]
    [InlineData("a.x", ShadowMode.Off, true, "TEXCOORD0", "all(x == float4(0.25, 0.75, 0, 0))")]
    [InlineData("a.x", ShadowMode.Off, true, "TEXCOORD1", "all(x == float4(0.25, 0.75, 0, 0))")]
    [InlineData("a.x", ShadowMode.Off, false, "TEXCOORD2", "all(abs(x.xy - 0.5) < 0.1) && all(x.zw == 0)")]
    [InlineData("a.pmx", ShadowMode.Off, true, "TEXCOORD0", "all(x == float4(0.25, 0.75, 0, 0))")]
    [InlineData("a.pmx", ShadowMode.Off, true, "TEXCOORD3", "all(x == 0)")]
    [InlineData("a.pmx", ShadowMode.Off, false, "COLOR0", "abs(x.b - 1) < 0.01")]
    public void PixelShader_ThatIsAlone_GetsWhatMmdHandsOver(string file, ShadowMode shadow, bool hasTexture, string register, string expected)
    {
        using var scene = new FxScene(gpu) { Shadow = shadow };
        PngWriter.Save(Path.Combine(scene.Files.Folder, "a.png"), TestImages.Solid(8, 8, 0, 255, 0));
        var thing = scene.Add(file, $$"""
            float4 ps(float4 x : {{register}}) : COLOR0 { return {{expected}} ? float4(0, 1, 0, 1) : float4(1, 0, 0, 1); }
            technique T { pass P { PixelShader = compile ps_3_0 ps(); } } technique S < string MMDPass = "object_ss"; > { pass P { PixelShader = compile ps_3_0 ps(); } }
            """);
        if (hasTexture)
        {
            (thing.Model.Textures, thing.Model.TexturePaths, thing.Model.Materials[0].TextureIndex) = (["a.png"], [Path.Combine(scene.Files.Folder, "a.png")], 0);
        }

        foreach (ref var vertex in thing.Model.Vertices.AsSpan())
        {
            vertex.Uv = new Vector2(0.25f, 0.75f);
        }

        if (file == "a.x")
        {
            thing.Panel = new AccessoryValues(true, default, default, 1, 1, shadow != ShadowMode.Off, default, Matrix4x4.Identity);
        }

        scene.Render();
        Assert.Empty(scene.Renderer.Warnings);
        Assert.Equal("0 255 0", MiddleOf(gpu.Gpu.ReadImage(scene.Renderer.Render(scene.Frame()))));
        gpu.CheckDebugLayer();
    }

    // ---- the whole reference

    /// <summary>The names under the marks of the reference, each with a declaration as it asks for.</summary>
    private static readonly (string Name, string Declaration)[] Reference =
    [
        .. new[] { "WORLD", "VIEW", "PROJECTION", "WORLDVIEW", "VIEWPROJECTION", "WORLDVIEWPROJECTION" }
            .SelectMany(name => new[] { "", "INVERSE", "TRANSPOSE", "INVERSETRANSPOSE" }.Select(ending => (name + ending, $"float4x4 X : {name}{ending};"))),
        .. new[] { "DIFFUSE", "AMBIENT", "EMISSIVE", "SPECULAR", "TOONCOLOR", "EDGECOLOR", "GROUNDSHADOWCOLOR", "ADDINGTEXTURE", "MULTIPLYINGTEXTURE", "ADDINGSPHERETEXTURE", "MULTIPLYINGSPHERETEXTURE", "LEFTMOUSEDOWN", "MIDDLEMOUSEDOWN", "RIGHTMOUSEDOWN" }
            .Select(name => (name, $"float4 X : {name};")),
        .. new[] { "SPECULARPOWER", "TIME", "ELAPSEDTIME" }.Select(name => (name, $"float X : {name};")),
        ("POSITION", "float3 X : POSITION < string Object = \"Light\"; >;"), ("DIRECTION", "float3 X : DIRECTION < string Object = \"Camera\"; >;"),
        ("MATERIALTEXTURE", "texture X : MATERIALTEXTURE;"), ("MATERIALSPHEREMAP", "texture X : MATERIALSPHEREMAP;"), ("MATERIALTOONTEXTURE", "texture X : MATERIALTOONTEXTURE;"),
        ("VIEWPORTPIXELSIZE", "float2 X : VIEWPORTPIXELSIZE;"), ("MOUSEPOSITION", "float2 X : MOUSEPOSITION;"), ("CONTROLOBJECT", "bool X : CONTROLOBJECT < string name = \"(self)\"; >;"),
        ("RENDERCOLORTARGET", "texture2D X : RENDERCOLORTARGET < int Width = 1; int Height = 1; >;"), ("RENDERDEPTHSTENCILTARGET", "texture2D X : RENDERDEPTHSTENCILTARGET < int Width = 1; int Height = 1; >;"),
        ("ANIMATEDTEXTURE", "texture2D X : ANIMATEDTEXTURE;"), ("OFFSCREENRENDERTARGET", "texture2D X : OFFSCREENRENDERTARGET < int Width = 1; int Height = 1; >;"),
        ("TEXTUREVALUE", "texture2D Y : RENDERCOLORTARGET < int Width = 1; int Height = 1; >; float4 X[1] : TEXTUREVALUE < string TextureName = \"Y\"; >;"),
        ("STANDARDSGLOBAL", "float X : STANDARDSGLOBAL < string ScriptOutput = \"color\"; string ScriptClass = \"object\"; string ScriptOrder = \"standard\"; string Script = \"\"; > = 0.8;"),
        .. new[] { "parthf", "spadd", "transp", "use_texture", "use_spheremap", "use_subtexture", "use_toon", "opadd" }.Select(name => (name, $"bool {name};")),
        ("VertexCount", "int VertexCount;"), ("SubsetCount", "int SubsetCount;"),
    ];

    public static TheoryData<string> ReferenceNames => new(Reference.Select(entry => entry.Name));

    /// <summary>None of them is refused, and each that is a number has a source: it does not keep what the file says.</summary>
    [Theory]
    [MemberData(nameof(ReferenceNames))]
    public void Reference_EverySemanticIsKnown(string name)
    {
        using var scene = new FxScene(gpu);
        var declaration = Reference.First(entry => entry.Name == name).Declaration;
        var isNumber = !declaration.StartsWith("texture", StringComparison.Ordinal) && name != "STANDARDSGLOBAL";
        var read = isNumber ? Regex.Match(declaration, @"^\w+ (\w+)").Groups[1].Value : name == "TEXTUREVALUE" ? "X[0]" : null;
        scene.Add("a.pmx", $$"""
            {{Vs}}{{declaration}}
            float4 ps() : COLOR0 { return {{(read is null ? "1" : name is "TEXTUREVALUE" ? read : $"dot({read}, {read}) >= 0 ? 1 : 0.5").Replace("dot(X, X)", declaration.StartsWith("float4x4", StringComparison.Ordinal) ? "X[0][0] * X[0][0]" : "dot(X, X)")}}; }
            {{Techniques("ps()")}}
            """);
        scene.Render();
        scene.Render();
        Assert.Empty(scene.Renderer.Warnings);
        if (isNumber)
        {
            var effect = scene.Files.Load(declaration);
            Assert.NotNull(SemanticBinder.Find(effect.Params[^1], _ => { }));
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>The list above has all of them, and _INDEX and MME_MIPMAP have tests of their own.</summary>
    [Fact]
    public void Reference_ListIsComplete()
    {
        var file = Path.Combine(Path.GetDirectoryName(TestPaths.Require("rayfull:"))!, "MME_docs", "REFERENCE.txt");
        Assert.SkipUnless(File.Exists(file), "REFERENCE.txt がありません。");
        var text = CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(File.ReadAllBytes(file));
        var names = Regex.Matches(text, @"^[ 　]*●([A-Za-z_]+)", RegexOptions.Multiline).Select(line => line.Groups[1].Value).Distinct().ToArray();
        Assert.True(names.Length > 30, string.Join(' ', names));

        // The last two are words of the language, from the part with advice.
        string[] others = ["_INDEX", "MME_MIPMAP", "MMD", "if", "uniform"];
        Assert.Empty(names.Except(Reference.Select(entry => entry.Name)).Except(others));
    }
}
