using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// A small scene of flat rectangles for tests of effects. The materials of an object are vertical strips next to
/// each other that fill the screen, both for effects that use the position as it is (<see cref="Vs"/>) and for the
/// standard drawing.
/// </summary>
internal sealed class FxScene(GpuFixture gpu, int width = 32, int height = 16) : IDisposable
{
    /// <summary>A vertex shader that ignores the camera.</summary>
    public const string Vs = "float4 vs(float4 p : POSITION) : POSITION { return p; }\n";

    /// <summary>For Draw=Buffer: also passes the texture coordinate on, moved to the middle of the pixel.</summary>
    public const string ScreenVs = """
        float2 ViewportSize : VIEWPORTPIXELSIZE;
        void screen(float4 p : POSITION, float2 uv : TEXCOORD0, out float4 o : POSITION, out float2 t : TEXCOORD0)
        { o = p; t = uv + 0.5 / ViewportSize; }

        """;

    public const string PostHeader = "float Script : STANDARDSGLOBAL < string ScriptClass = \"scene\"; string ScriptOrder = \"postprocess\"; > = 0.8;\n";

    public FxFiles Files { get; } = new();

    public List<ObjectState> Objects { get; } = [];

    public ShadowMode Shadow { get; init; } = ShadowMode.Off;

    public bool GroundShadow { get; init; }

    public float GroundShadowStrength { get; init; } = 1;

    public bool IsGroundShadowTransparent { get; init; } = true;

    public Vector3 PmdEdgeColor { get; init; }

    public bool Antialias { get; init; }

    public bool IsWireframe { get; set; }

    public bool HasMipmaps { get; set; } = true;

    public Vector3 Background { get; set; }

    public ScreenCapture ScreenCapture { get; set; }

    public object? Film { get; set; }

    /// <summary>As of an .emm; null for a scene without.</summary>
    public ImmutableArray<EffectTab>? Tabs { get; set; }

    public Vector3 LightColor { get; init; } = Vector3.One;

    public FrameRenderer Renderer => field ??= new FrameRenderer(gpu.Gpu, Files.Cache, Compiler, cancel: Cancel);

    /// <summary>Null for the usual one.</summary>
    public EffectCompiler? Compiler { get; init; }

    public CancellationToken Cancel { get; init; }

    /// <summary>Shaders for a pass with the given pixel shader call.</summary>
    public static string Pass(string ps, string vs = "vs()") => $"VertexShader = compile vs_3_0 {vs}; PixelShader = compile ps_3_0 {ps};";

    /// <summary>A pixel shader and techniques that draw one colour.</summary>
    public static string Solid(string color) => $$"""
        {{Vs}}
        float4 ps() : COLOR0 { return float4({{color}}); }
        technique Main { pass P { {{Pass("ps()")}} } }
        technique MainSs < string MMDPass = "object_ss"; > { pass P { {{Pass("ps()")}} } }
        """;

    /// <param name="effect">The text of its effect file; null for none.</param>
    /// <param name="height">Only in the world matrix, which most of the shaders here ignore.</param>
    /// <param name="change">Changes the model before it is used.</param>
    /// <param name="bones">Where the bones of the model are. No vertex hangs on them.</param>
    public ObjectState Add(
        string file, string? effect = null, int materials = 1, float left = -1, float right = 1, float z = 0.5f, float height = 0, Action<ModelData>? change = null, params Vector3[] bones)
    {
        var positions = new List<Vector3>();
        var indices = new List<int>();
        var model = new ModelData { Format = Path.GetExtension(file) switch { ".x" => ModelFormat.X, ".pmd" => ModelFormat.Pmd, _ => ModelFormat.Pmx } };
        for (var i = 0; i < materials; i++)
        {
            var (a, b) = (left + ((right - left) * i / materials), left + ((right - left) * (i + 1) / materials));
            indices.AddRange(new[] { 0, 1, 2, 0, 2, 3 }.Select(index => index + (i * 4)));
            positions.AddRange([new(a, 1, z), new(b, 1, z), new(b, -1, z), new(a, -1, z)]);
        }

        model.Vertices = [.. positions.Select(position => new Vertex { Position = position, Normal = -Vector3.UnitZ, Bone0 = -1, Bone1 = -1, Bone2 = -1, Bone3 = -1 })];
        model.Bones = [.. bones.Select((bone, i) => BoneModels.Bone($"{i}", bone))];
        model.Indices = [.. indices];
        model.Materials = [.. Enumerable.Range(0, materials).Select(i => new Material { IndexStart = i * 6, IndexCount = 6, Flags = MaterialFlags.SelfShadow | MaterialFlags.SelfShadowMap | MaterialFlags.GroundShadow })];
        change?.Invoke(model);
        var state = new ObjectState { File = Path.Combine(Files.Folder, file), Pose = new SceneModel(model), World = Matrix4x4.CreateTranslation(0, height, 0) };
        for (var i = 0; i < materials; i++)
        {
            state.Materials[i] = new MaterialState { Diffuse = new Vector4(0, 0, 1, 1) };
        }

        if (effect is not null)
        {
            Assign(state, "main", $"{Objects.Count}.fx", effect);
        }

        Objects.Add(state);
        return state;
    }

    /// <summary>To be used before the object is drawn for the first time.</summary>
    /// <param name="normal">Gives the normal of the vertex at a position.</param>
    public static void SetNormals(ObjectState state, Func<Vector3, Vector3> normal)
    {
        foreach (ref var vertex in state.Model.Vertices.AsSpan())
        {
            vertex.Normal = Vector3.Normalize(normal(vertex.Position));
        }
    }

    public void Assign(ObjectState state, string tab, string file, string effect, params int[] materials) =>
        state.Effects = [.. state.Effects, new EffectAssignment(tab, Files.Write(file, effect), materials.Length == 0 ? null : materials)];

    public FrameState Frame() => new()
    {
        // At this distance the camera sees a little less than the rectangle from -1 to 1.
        Camera = new Camera(Vector3.Zero, 2, Vector3.Zero, MathF.PI / 6, 1),
        Light = new Light(Vector3.Normalize(new Vector3(-0.5f, -1, 0.5f)), LightColor),
        Objects = [.. Objects],
        Width = width,
        Height = height,
        ShadowMode = Shadow,
        GroundShadow = GroundShadow,
        GroundShadowStrength = GroundShadowStrength,
        IsGroundShadowTransparent = IsGroundShadowTransparent,
        PmdEdgeColor = PmdEdgeColor,
        Antialias = Antialias,
        IsWireframe = IsWireframe,
        HasMipmaps = HasMipmaps,
        Background = Background,
        ScreenCapture = ScreenCapture,
        Film = Film,
        EffectTabs = Tabs,
    };

    /// <summary>Draws a frame and returns the colour (red, green, blue, alpha as bytes) at places from 0 to 1 across the middle.</summary>
    public string[] Render(params float[] places)
    {
        var pixels = gpu.Gpu.ReadBack(Renderer.Render(Frame()));
        return [.. (places.Length == 0 ? [0.5f] : places).Select(place =>
        {
            var at = ((height / 2 * width) + (int)(place * width)) * 4;
            return $"{pixels[at + 2]} {pixels[at + 1]} {pixels[at]}";
        })];
    }

    public void Dispose()
    {
        Renderer.Dispose();
        Files.Dispose();
    }
}
