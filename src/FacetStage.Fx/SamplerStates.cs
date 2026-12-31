namespace FacetStage.Fx;

/// <summary>The Direct3D 9 sampler states, starting from D3D9's own defaults. Compared by value.</summary>
public sealed record SamplerStates
{
    public static SamplerStates Default { get; } = new();

    public D3D9Address AddressU { get; init; } = D3D9Address.Wrap;
    public D3D9Address AddressV { get; init; } = D3D9Address.Wrap;
    public D3D9Address AddressW { get; init; } = D3D9Address.Wrap;

    /// <summary>0xAARRGGBB.</summary>
    public uint BorderColor { get; init; }

    public D3D9Filter MagFilter { get; init; } = D3D9Filter.Point;
    public D3D9Filter MinFilter { get; init; } = D3D9Filter.Point;
    public D3D9Filter MipFilter { get; init; } = D3D9Filter.None;
    public float MipMapLodBias { get; init; }

    /// <summary>The most detailed level that may be used.</summary>
    public int MaxMipLevel { get; init; }

    /// <summary>Null when the effect does not say: Direct3D 9 has 1, but MMD changes that for its first samplers.</summary>
    public int? MaxAnisotropy { get; init; }

    /// <summary>
    /// Decode sRGB when reading. DX12 decides this by the view of the texture and not by the sampler, so the
    /// renderer passes it on where it binds the texture.
    /// </summary>
    public bool SrgbTexture { get; init; }
}
