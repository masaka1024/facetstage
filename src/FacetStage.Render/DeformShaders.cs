using FacetStage.Fx;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>deform.hlsl, made when the first model needs it.</summary>
internal sealed class DeformShaders(Gpu gpu) : IDisposable
{
    /// <summary>The numbers in b0.</summary>
    public const int Numbers = 6;

    /// <summary>The buffers t0 to t5.</summary>
    public const int Inputs = 6;

    /// <summary>The place of u0 in the table, behind the buffers that are read.</summary>
    public const int Result = Inputs;

    /// <summary>Views in the table.</summary>
    public const int Views = Inputs + 1;

    public const uint TableParameter = 1;

    private ID3D12RootSignature? _signature;
    private ID3D12PipelineState? _body, _outline;

    public ID3D12RootSignature Signature => _signature ??= gpu.Guard("変形の準備", CreateSignature);

    public ID3D12PipelineState Body => _body ??= Create("deform");

    public ID3D12PipelineState Outline => _outline ??= Create("outline");

    public void Dispose()
    {
        _body?.Dispose();
        _outline?.Dispose();
        _signature?.Dispose();
    }

    /// <summary>
    /// All buffers are in a table, because only there a view has a size: Direct3D 12 then gives 0 for what is read outside of it and drops what is
    /// written there. A buffer set directly in the root signature is only an address, and doing so can make the graphics card hang.
    /// </summary>
    private ID3D12RootSignature CreateSignature()
    {
        var description = new RootSignatureDescription(RootSignatureFlags.None,
        [
            new RootParameter(new RootConstants(0, 0, Numbers), ShaderVisibility.All),
            new RootParameter(new RootDescriptorTable(
                new DescriptorRange(DescriptorRangeType.ShaderResourceView, Inputs, 0), new DescriptorRange(DescriptorRangeType.UnorderedAccessView, 1, 0)), ShaderVisibility.All),
        ]);
        return gpu.Device.CreateRootSignature(in description, RootSignatureVersion.Version1);
    }

    private ID3D12PipelineState Create(string entry)
    {
        var code = ShaderCompiler.CompileOwn(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "deform.hlsl")), entry, "cs_5_0");
        return gpu.Guard("変形の準備", () => gpu.Device.CreateComputePipelineState(new ComputePipelineStateDescription { RootSignature = Signature, ComputeShader = code }));
    }
}
