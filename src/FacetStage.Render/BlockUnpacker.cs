using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace FacetStage.Render;

/// <summary>
/// Turns compressed levels into pixels, on the graphics card so that they are what it reads of the blocks itself. Needed where
/// DX12 does not take the blocks: sizes that are no multiple of four, and textures whose smaller levels have to be made.
/// </summary>
internal sealed class BlockUnpacker(Gpu gpu)
{
    private const string Source = """
        cbuffer Options : register(b0) { int Divide; };
        Texture2D<float4> Blocks : register(t0);

        float4 vs(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }

        float4 ps(float4 position : SV_Position) : SV_Target
        {
            float4 pixel = Blocks.Load(int3(position.xy, 0));
            if (Divide) pixel.rgb = pixel.a > 0 ? saturate(pixel.rgb / pixel.a) : 0;
            return pixel;
        }
        """;

    private static readonly RenderStates States = new() { CullMode = D3D9Cull.None, ZEnable = false };

    private ShaderPair? _shaders;

    /// <summary>
    /// The format for the pixels, four to eight times as large as the blocks. Eight bits hold all that DXT and BC7 give; the
    /// others have more, negative values or values above 1. What a shader reads of missing components stays the same.
    /// </summary>
    public static FormatInfo Target(FormatInfo blocks) => FormatTable.Get(blocks.View switch
    {
        Format.BC4_UNorm or Format.BC4_SNorm => D3D9Format.R16F,
        Format.BC5_UNorm or Format.BC5_SNorm => D3D9Format.G16R16F,
        Format.BC6H_Uf16 or Format.BC6H_Sf16 => D3D9Format.A16B16G16R16F,
        _ => D3D9Format.A8B8G8R8,
    }) with { Mapping = blocks.Mapping };

    /// <summary>The level widened to whole blocks. Its data is the same.</summary>
    public static DdsMip Whole(FormatInfo blocks, DdsMip level) =>
        level with { Width = level.RowPitch / blocks.BlockBytes * blocks.BlockSize, Height = blocks.Rows(level.Height) * blocks.BlockSize };

    /// <summary>Changes the list's states; the context has to set its own again afterwards.</summary>
    /// <param name="divide">Divide the colours by alpha, for formats that store them multiplied.</param>
    public void Record(CommandContext context, GpuTexture blocks, GpuTexture target, int level, bool divide)
    {
        _shaders ??= new ShaderPair(ShaderCompiler.CompileOwn(Source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn(Source, "ps", "ps_5_0"));
        var list = context.List;
        list.SetPipelineState(gpu.Pipelines.Get(_shaders, States, new TargetFormats(target.Format)));
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.Transition(blocks, ResourceStates.AllShaderResource, 0);
        context.Transition(target, ResourceStates.RenderTarget, level);
        var (width, height) = (target.LevelWidth(level), target.LevelHeight(level));
        list.OMSetRenderTargets(target.TargetView(level, false).Handle);
        list.RSSetViewport(0, 0, width, height);
        list.RSSetScissorRect(new RawRect(0, 0, width, height));

        ReadOnlySpan<int> options = [divide ? 1 : 0, 0, 0, 0];
        var constants = context.Upload(options.Length * sizeof(int), 256);
        MemoryMarshal.AsBytes(options).CopyTo(constants.Bytes);
        list.SetGraphicsRootConstantBufferView(RootLayout.ConstantParameter(ShaderStage.Pixel, 0), constants.GpuAddress);
        context.SetSingleView(blocks.StoredLevelView(0));
        list.DrawInstanced(3, 1, 0, 0);
    }
}
