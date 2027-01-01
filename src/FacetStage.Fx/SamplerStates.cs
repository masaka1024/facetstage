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

    /// <summary>Null is 1, as in Direct3D 9.</summary>
    public int? MaxAnisotropy { get; init; }

    /// <summary>
    /// Decode sRGB when reading. DX12 decides this by the view of the texture and not by the sampler, so the
    /// renderer passes it on where it binds the texture.
    /// </summary>
    public bool SrgbTexture { get; init; }

    /// <summary>These where <paramref name="said"/> has them, and the others from <paramref name="start"/>: Direct3D 9 leaves a state that an effect does not name as it is.</summary>
    public SamplerStates Over(SamplerStates start, SamplerParts said) => new()
    {
        AddressU = From(SamplerParts.AddressU, said, start).AddressU,
        AddressV = From(SamplerParts.AddressV, said, start).AddressV,
        AddressW = From(SamplerParts.AddressW, said, start).AddressW,
        BorderColor = From(SamplerParts.BorderColor, said, start).BorderColor,
        MagFilter = From(SamplerParts.MagFilter, said, start).MagFilter,
        MinFilter = From(SamplerParts.MinFilter, said, start).MinFilter,
        MipFilter = From(SamplerParts.MipFilter, said, start).MipFilter,
        MipMapLodBias = From(SamplerParts.MipMapLodBias, said, start).MipMapLodBias,
        MaxMipLevel = From(SamplerParts.MaxMipLevel, said, start).MaxMipLevel,
        MaxAnisotropy = From(SamplerParts.MaxAnisotropy, said, start).MaxAnisotropy,
        SrgbTexture = From(SamplerParts.SrgbTexture, said, start).SrgbTexture,
    };

    private SamplerStates From(SamplerParts part, SamplerParts said, SamplerStates start) => (said & part) != 0 ? this : start;
}

/// <summary>The sampler states by their names in an effect.</summary>
[Flags]
public enum SamplerParts
{
    None = 0, AddressU = 1, AddressV = 2, AddressW = 4, BorderColor = 8, MagFilter = 16, MinFilter = 32, MipFilter = 64, MipMapLodBias = 128, MaxMipLevel = 256, MaxAnisotropy = 512, SrgbTexture = 1024,
    Filter = MagFilter | MinFilter | MipFilter,
}
