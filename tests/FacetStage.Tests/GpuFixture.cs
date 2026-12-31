using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;

namespace FacetStage.Tests;

/// <summary>GPU tests share one device and run one after the other: Windows has one device per adapter.</summary>
[CollectionDefinition(Name)]
public sealed class GpuCollection : ICollectionFixture<GpuFixture>
{
    public const string Name = "gpu";
}

public sealed class GpuFixture : IDisposable
{
    /// <summary>
    /// A D3D9 style quad over the whole target: corners at -1 and 1, and half a texel added to the texture
    /// coordinate, as MME effects do.
    /// </summary>
    public const string QuadVs = """
        float4 Offset : register(c0);
        void vs(float3 p : POSITION, float2 uv : TEXCOORD0, out float4 position : SV_Position, out float2 coord : TEXCOORD0)
        {
            position = float4(p, 1);
            coord = uv + Offset.xy;
        }
        """;

    public const string CopyPs = """
        sampler2D Image : register(s0);
        float4 ps(float4 position : SV_Position, float2 coord : TEXCOORD0) : COLOR0 { return tex2D(Image, coord); }
        """;

    /// <summary>Returns the constant b0.</summary>
    public const string ColorPs = """
        float4 Color : register(c0);
        float4 ps(float4 position : SV_Position, float2 coord : TEXCOORD0) : COLOR0 { return Color; }
        """;

    public static readonly RenderStates NoDepth = new() { ZEnable = false };

    private static readonly float[] QuadVertices =
    [
        -1, 1, 0, 0, 0,
        1, 1, 0, 1, 0,
        -1, -1, 0, 0, 1,
        1, -1, 0, 1, 1,
    ];

    private readonly Dictionary<(string, string), ShaderPair> _shaders = [];
    private readonly Gpu? _gpu;
    private readonly string _unavailable;

    public GpuFixture() => (_gpu, _unavailable) = Open(debug => Gpu.Create(debug));

    /// <summary>
    /// A missing debug layer or adapter is a property of the PC: the tests are skipped with that reason, as far
    /// as they need it. Any other failure is a bug and fails them.
    /// </summary>
    public static (Gpu? Gpu, string Unavailable) Open(Func<bool, Gpu> create)
    {
        var reason = "";
        try
        {
            try
            {
                return (create(true), reason);
            }
            catch (GpuException error) when (error.Problem == GpuProblem.NoDebugLayer)
            {
                reason = error.Message;
                return (create(false), reason);
            }
        }
        catch (GpuException error) when (error.Problem == GpuProblem.NoAdapter)
        {
            return (null, error.Message);
        }
    }

    public Gpu Gpu
    {
        get
        {
            Assert.SkipWhen(_gpu is null, _unavailable);
            return _gpu!;
        }
    }

    /// <summary>The last line of every GPU test. Shows the test as skipped, not passed, when nothing watched.</summary>
    public void CheckDebugLayer()
    {
        Assert.SkipUnless(Gpu.DebugActive, _unavailable);
        Assert.Empty(Gpu.DebugErrors);
    }

    public ShaderPair Shaders(string ps, string vs = QuadVs)
    {
        if (!_shaders.TryGetValue((vs, ps), out var pair))
        {
            _shaders.Add((vs, ps), pair = new ShaderPair(Compile(vs, "vs"), ps.Length == 0 ? [] : Compile(ps, "ps")));
        }

        return pair;
    }

    /// <summary>Draws the quad into the current targets.</summary>
    public void Quad(CommandContext context, string ps, RenderStates states, GpuTexture? source = null, SamplerStates? sampler = null, float z = 0, Vector4? color = null)
    {
        var vertices = (float[])QuadVertices.Clone();
        for (var i = 2; i < vertices.Length; i += 5)
        {
            vertices[i] = z;
        }

        context.SetPipeline(Shaders(ps), states);
        context.SetVertices<float>(vertices);
        var offset = source is null ? default : new Vector4(0.5f / source.Width, 0.5f / source.Height, 0, 0);
        context.SetConstants(ShaderStage.Vertex, 0, Bytes(offset));
        context.SetConstants(ShaderStage.Pixel, 0, Bytes(color ?? default));
        context.SetTexture(ShaderStage.Pixel, 0, source, sampler?.SrgbTexture ?? false);
        context.SetSampler(ShaderStage.Pixel, 0, sampler ?? SamplerStates.Default);
        context.Draw(PrimitiveTopology.TriangleStrip, 4);
    }

    /// <summary>What a shader reads from the middle of level 0 of a texture.</summary>
    public Vector4 Sample(GpuTexture texture, SamplerStates? sampler = null)
    {
        using var target = Gpu.CreateTarget(1, 1, D3D9Format.A32B32G32R32F);
        Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            Quad(context, CopyPs, NoDepth, texture, sampler);
        });
        return MemoryMarshal.Cast<byte, Vector4>(Gpu.ReadBack(target))[0];
    }

    public static byte[] Bytes(Vector4 value) => MemoryMarshal.AsBytes([value]).ToArray();

    /// <summary>Also fails the run for textures the tests or the renderer forgot.</summary>
    public void Dispose()
    {
        if (_gpu is not null)
        {
            _gpu.Dispose();
            Assert.Empty(_gpu.DebugErrors);
        }
    }

    private static byte[] Compile(string source, string entry)
    {
        var output = ShaderCompiler.Compile(System.Text.Encoding.UTF8.GetBytes(source), "test.hlsl", entry, entry + "_5_0");
        Assert.True(output.Code is not null, output.Messages);
        return output.Code!;
    }
}
