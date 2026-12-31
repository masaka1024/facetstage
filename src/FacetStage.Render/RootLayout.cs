using FacetStage.Fx;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// The one root signature every shader uses. For each stage: constant buffers b0 to b2, then a table with the
/// textures t0 to t15 and one with the samplers s0 to s15 (as many as D3D9's shader model 3 has).
/// </summary>
internal static class RootLayout
{
    public const int ConstantBuffers = 3;
    public const int Slots = 16;

    private const int PerStage = ConstantBuffers + 2;

    public static uint ConstantParameter(ShaderStage stage, int register) => (uint)((int)stage * PerStage + register);

    public static uint TextureParameter(ShaderStage stage) => (uint)((int)stage * PerStage + ConstantBuffers);

    public static uint SamplerParameter(ShaderStage stage) => TextureParameter(stage) + 1;

    public static ID3D12RootSignature Create(ID3D12Device device)
    {
        var parameters = new List<RootParameter>();
        foreach (var visibility in (ReadOnlySpan<ShaderVisibility>)[ShaderVisibility.Vertex, ShaderVisibility.Pixel])
        {
            for (uint register = 0; register < ConstantBuffers; register++)
            {
                parameters.Add(new RootParameter(RootParameterType.ConstantBufferView, new RootDescriptor(register, 0), visibility));
            }

            parameters.Add(Table(DescriptorRangeType.ShaderResourceView, visibility));
            parameters.Add(Table(DescriptorRangeType.Sampler, visibility));
        }

        var description = new RootSignatureDescription(
            RootSignatureFlags.AllowInputAssemblerInputLayout
            | RootSignatureFlags.DenyHullShaderRootAccess
            | RootSignatureFlags.DenyDomainShaderRootAccess
            | RootSignatureFlags.DenyGeometryShaderRootAccess,
            [.. parameters]);
        return device.CreateRootSignature(in description, RootSignatureVersion.Version1);
    }

    private static RootParameter Table(DescriptorRangeType type, ShaderVisibility visibility) =>
        new(new RootDescriptorTable(new DescriptorRange(type, Slots, 0)), visibility);
}
