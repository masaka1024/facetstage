using System.Runtime.InteropServices;
using FacetStage.Fx;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>Draws each mip level from the one above it.</summary>
internal sealed class MipGenerator(Gpu gpu)
{
    /// <summary>
    /// Measured in units of 1/Target of a source pixel, target pixel p covers [p * Source, (p + 1) * Source) and
    /// source pixel i covers [i * Target, (i + 1) * Target), so the overlap is exact in whole numbers. A level is
    /// half the size rounded down, so at most three source pixels are touched in each direction.
    /// </summary>
    private const string Source = """
        cbuffer Sizes : register(b0) { int2 Source; int2 Target; };
        Texture2D<float4> Above : register(t0);

        float4 vs(uint id : SV_VertexID) : SV_Position
        {
            return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
        }

        float4 ps(float4 position : SV_Position) : SV_Target
        {
            int2 low = int2(position.xy) * Source;
            int2 high = low + Source;
            int2 first = low / Target;
            float4 sum = 0;
            for (int y = 0; y < 3; y++)
            {
                for (int x = 0; x < 3; x++)
                {
                    int2 texel = first + int2(x, y);
                    int2 overlap = min(high, (texel + 1) * Target) - max(low, texel * Target);
                    if (overlap.x > 0 && overlap.y > 0)
                    {
                        float2 weight = float2(overlap) / float2(Source);
                        sum += Above.Load(int3(texel, 0)) * (weight.x * weight.y);
                    }
                }
            }
            return sum;
        }
        """;

    /// <summary>The same for the layers of a volume, of which there are also half as many in each level.</summary>
    private const string VolumeSource = """
        cbuffer Sizes : register(b0) { int3 Source; int Layer; int3 Target; };
        Texture3D<float4> Above : register(t0);

        float4 vs(uint id : SV_VertexID) : SV_Position
        {
            return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
        }

        float4 ps(float4 position : SV_Position) : SV_Target
        {
            int3 low = int3(position.xy, Layer) * Source;
            int3 high = low + Source;
            int3 first = low / Target;
            float4 sum = 0;
            for (int i = 0; i < 27; i++)
            {
                int3 texel = first + int3(i % 3, i / 3 % 3, i / 9);
                int3 overlap = min(high, (texel + 1) * Target) - max(low, texel * Target);
                if (all(overlap > 0))
                {
                    float3 weight = float3(overlap) / float3(Source);
                    sum += Above.Load(int4(texel, 0)) * (weight.x * weight.y * weight.z);
                }
            }
            return sum;
        }
        """;

    private static readonly RenderStates States = new() { CullMode = D3D9Cull.None, ZEnable = false };

    private ShaderPair? _shaders;
    private ShaderPair? _volumeShaders;

    /// <summary>Changes the list's states; the context has to set its own again afterwards.</summary>
    public void Record(CommandContext context, GpuTexture texture, int from)
    {
        var isVolume = texture.Kind == TextureKind.Volume;
        var shaders = isVolume ? _volumeShaders ??= Compile(VolumeSource) : _shaders ??= Compile(Source);
        var list = context.List;
        list.SetPipelineState(gpu.Pipelines.Get(shaders, States, new TargetFormats(texture.Format)));
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        for (var level = from + 1; level < texture.Levels; level++)
        {
            var (width, height) = (texture.LevelWidth(level), texture.LevelHeight(level));
            context.Transition(texture, ResourceStates.AllShaderResource, level - 1);
            context.Transition(texture, ResourceStates.RenderTarget, level);
            list.RSSetViewport(0, 0, width, height);
            list.RSSetScissorRect(new RawRect(0, 0, width, height));
            context.SetSingleView(texture.StoredLevelView(level - 1));
            for (var layer = 0; layer < texture.LevelDepth(level); layer++)
            {
                list.OMSetRenderTargets((isVolume ? texture.TargetView(level, false, layer) : texture.TargetView(level, false)).Handle);
                ReadOnlySpan<int> sizes = isVolume
                    ? [texture.LevelWidth(level - 1), texture.LevelHeight(level - 1), texture.LevelDepth(level - 1), layer, width, height, texture.LevelDepth(level), 0]
                    : [texture.LevelWidth(level - 1), texture.LevelHeight(level - 1), width, height];
                var constants = context.Upload(sizes.Length * sizeof(int), 256);
                MemoryMarshal.AsBytes(sizes).CopyTo(constants.Bytes);
                list.SetGraphicsRootConstantBufferView(RootLayout.ConstantParameter(ShaderStage.Pixel, 0), constants.GpuAddress);
                list.DrawInstanced(3, 1, 0, 0);
            }
        }
    }

    private static ShaderPair Compile(string source) => new(ShaderCompiler.CompileOwn(source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn(source, "ps", "ps_5_0"));
}
