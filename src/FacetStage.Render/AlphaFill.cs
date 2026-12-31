using FacetStage.Fx;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// Sets the alpha of level 0 to 1 and leaves the colours. Needed after a whole-resource write from a format
/// with alpha into one without, see <see cref="FormatInfo.AlphaIsAlwaysOne"/>.
/// </summary>
internal sealed class AlphaFill(Gpu gpu)
{
    private const string Source = """
        float4 vs(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }
        float4 ps() : SV_Target { return 1; }
        """;

    private static readonly RenderStates OnlyAlpha = new() { CullMode = D3D9Cull.None, ZEnable = false, ColorWriteEnable = 8 };

    private ShaderPair? _shaders;

    /// <summary>Changes the list's states; the context has to set its own again afterwards.</summary>
    public void Record(CommandContext context, GpuTexture texture)
    {
        _shaders ??= new ShaderPair(ShaderCompiler.CompileOwn(Source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn(Source, "ps", "ps_5_0"));

        // The pipeline cache never writes alpha for X8R8G8B8; its sibling with alpha has the same DX12 format.
        var pipeline = gpu.Pipelines.Get(_shaders, OnlyAlpha, new TargetFormats(D3D9Format.A8R8G8B8));
        var list = context.List;
        context.Transition(texture, ResourceStates.RenderTarget, 0);
        list.SetPipelineState(pipeline);
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        list.OMSetRenderTargets(texture.TargetView(0, false).Handle);
        list.RSSetViewport(0, 0, texture.Width, texture.Height);
        list.RSSetScissorRect(new RawRect(0, 0, texture.Width, texture.Height));
        list.DrawInstanced(3, 1, 0, 0);
    }
}
