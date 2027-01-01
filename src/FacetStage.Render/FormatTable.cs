using FacetStage.Formats;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Source = Vortice.Direct3D12.ShaderComponentMappingSource;

namespace FacetStage.Render;

/// <summary>The Direct3D 9 formats this program knows, under their D3D9 names.</summary>
public enum D3D9Format
{
    A8R8G8B8, X8R8G8B8, A8B8G8R8,
    A16B16G16R16F, R16F, R32F, G16R16F, G32R32F, A32B32G32R32F, A2B10G10R10, G16R16, A16B16G16R16,
    L8, A8L8, A8,
    DXT1, DXT2, DXT3, DXT4, DXT5,
    D24S8, D24X8,
}

/// <summary>How a D3D9 format is kept in DX12.</summary>
public sealed record FormatInfo
{
    public required D3D9Format Format { get; init; }

    /// <summary>The format of the resource: typeless when there is an sRGB twin, so both views can be made.</summary>
    public required Format Resource { get; init; }

    /// <summary>The format of the stored values, for views, resolving and rendering.</summary>
    public required Format View { get; init; }

    /// <summary>The sRGB twin of <see cref="View"/>, or Unknown: D3D9's sRGB states then have no effect.</summary>
    public Format SrgbView { get; init; } = Vortice.DXGI.Format.Unknown;

    /// <summary>What a shader reads as red, green, blue and alpha (Shader4ComponentMapping).</summary>
    public uint Mapping { get; init; } = ShaderComponentMapping.Default;

    /// <summary>Bytes per pixel, or per block for the compressed formats.</summary>
    public required int BlockBytes { get; init; }

    /// <summary>4 for the compressed formats, otherwise 1.</summary>
    public int BlockSize { get; init; } = 1;

    public bool IsDepth { get; init; }

    public bool IsCompressed => BlockSize > 1;

    /// <summary>
    /// X8 formats have no alpha. The byte is kept at 1 all the time (cleared to 1, never written), so reading
    /// it, blending with it and copying it all behave as in D3D9.
    /// </summary>
    public bool AlphaIsAlwaysOne => Format == D3D9Format.X8R8G8B8;

    public Format ViewFor(bool srgb) => srgb && SrgbView != Vortice.DXGI.Format.Unknown ? SrgbView : View;

    public int RowBytes(int width) => (width + BlockSize - 1) / BlockSize * BlockBytes;

    public int Rows(int height) => (height + BlockSize - 1) / BlockSize;
}

/// <summary>Maps D3D9 formats to DX12, including what D3D9 returns for components a format does not have.</summary>
public static class FormatTable
{
    private static readonly uint OnlyRed = Map(Source.FromMemoryComponent0, Source.ForceValue1, Source.ForceValue1, Source.ForceValue1);
    private static readonly uint RedGreen = Map(Source.FromMemoryComponent0, Source.FromMemoryComponent1, Source.ForceValue1, Source.ForceValue1);
    private static readonly uint NoAlpha = Map(Source.FromMemoryComponent0, Source.FromMemoryComponent1, Source.FromMemoryComponent2, Source.ForceValue1);
    private static readonly uint Luminance = Map(Source.FromMemoryComponent0, Source.FromMemoryComponent0, Source.FromMemoryComponent0, Source.ForceValue1);
    private static readonly uint LuminanceAlpha = Map(Source.FromMemoryComponent0, Source.FromMemoryComponent0, Source.FromMemoryComponent0, Source.FromMemoryComponent1);

    private static readonly Dictionary<D3D9Format, FormatInfo> Infos = new FormatInfo[]
    {
        new() { Format = D3D9Format.A8R8G8B8, Resource = Format.B8G8R8A8_Typeless, View = Format.B8G8R8A8_UNorm, SrgbView = Format.B8G8R8A8_UNorm_SRgb, BlockBytes = 4 },
        new() { Format = D3D9Format.X8R8G8B8, Resource = Format.B8G8R8A8_Typeless, View = Format.B8G8R8A8_UNorm, SrgbView = Format.B8G8R8A8_UNorm_SRgb, BlockBytes = 4, Mapping = NoAlpha },
        new() { Format = D3D9Format.A8B8G8R8, Resource = Format.R8G8B8A8_Typeless, View = Format.R8G8B8A8_UNorm, SrgbView = Format.R8G8B8A8_UNorm_SRgb, BlockBytes = 4 },
        new() { Format = D3D9Format.A2B10G10R10, Resource = Format.R10G10B10A2_UNorm, View = Format.R10G10B10A2_UNorm, BlockBytes = 4 },
        new() { Format = D3D9Format.A16B16G16R16F, Resource = Format.R16G16B16A16_Float, View = Format.R16G16B16A16_Float, BlockBytes = 8 },
        new() { Format = D3D9Format.A32B32G32R32F, Resource = Format.R32G32B32A32_Float, View = Format.R32G32B32A32_Float, BlockBytes = 16 },
        new() { Format = D3D9Format.A16B16G16R16, Resource = Format.R16G16B16A16_UNorm, View = Format.R16G16B16A16_UNorm, BlockBytes = 8 },
        new() { Format = D3D9Format.R16F, Resource = Format.R16_Float, View = Format.R16_Float, BlockBytes = 2, Mapping = OnlyRed },
        new() { Format = D3D9Format.R32F, Resource = Format.R32_Float, View = Format.R32_Float, BlockBytes = 4, Mapping = OnlyRed },
        new() { Format = D3D9Format.G16R16F, Resource = Format.R16G16_Float, View = Format.R16G16_Float, BlockBytes = 4, Mapping = RedGreen },
        new() { Format = D3D9Format.G32R32F, Resource = Format.R32G32_Float, View = Format.R32G32_Float, BlockBytes = 8, Mapping = RedGreen },
        new() { Format = D3D9Format.G16R16, Resource = Format.R16G16_UNorm, View = Format.R16G16_UNorm, BlockBytes = 4, Mapping = RedGreen },
        new() { Format = D3D9Format.L8, Resource = Format.R8_UNorm, View = Format.R8_UNorm, BlockBytes = 1, Mapping = Luminance },
        new() { Format = D3D9Format.A8L8, Resource = Format.R8G8_UNorm, View = Format.R8G8_UNorm, BlockBytes = 2, Mapping = LuminanceAlpha },
        new() { Format = D3D9Format.A8, Resource = Format.A8_UNorm, View = Format.A8_UNorm, BlockBytes = 1 }, // reads (0,0,0,A) by itself
        new() { Format = D3D9Format.DXT1, Resource = Format.BC1_Typeless, View = Format.BC1_UNorm, SrgbView = Format.BC1_UNorm_SRgb, BlockBytes = 8, BlockSize = 4 },
        new() { Format = D3D9Format.DXT2, Resource = Format.BC2_Typeless, View = Format.BC2_UNorm, SrgbView = Format.BC2_UNorm_SRgb, BlockBytes = 16, BlockSize = 4 },
        new() { Format = D3D9Format.DXT3, Resource = Format.BC2_Typeless, View = Format.BC2_UNorm, SrgbView = Format.BC2_UNorm_SRgb, BlockBytes = 16, BlockSize = 4 },
        new() { Format = D3D9Format.DXT4, Resource = Format.BC3_Typeless, View = Format.BC3_UNorm, SrgbView = Format.BC3_UNorm_SRgb, BlockBytes = 16, BlockSize = 4 },
        new() { Format = D3D9Format.DXT5, Resource = Format.BC3_Typeless, View = Format.BC3_UNorm, SrgbView = Format.BC3_UNorm_SRgb, BlockBytes = 16, BlockSize = 4 },
        new() { Format = D3D9Format.D24S8, Resource = Format.D24_UNorm_S8_UInt, View = Format.D24_UNorm_S8_UInt, BlockBytes = 4, IsDepth = true },
        new() { Format = D3D9Format.D24X8, Resource = Format.D24_UNorm_S8_UInt, View = Format.D24_UNorm_S8_UInt, BlockBytes = 4, IsDepth = true },
    }.ToDictionary(info => info.Format);

    public static FormatInfo Get(D3D9Format format) => Infos[format];

    /// <summary>Finds a format by its D3D9 name; the prefixes D3DFMT_ and FMT_ and the letter case do not matter.</summary>
    public static FormatInfo Get(string d3d9Name)
    {
        var name = d3d9Name.Trim();
        foreach (var prefix in (ReadOnlySpan<string>)["D3DFMT_", "FMT_"])
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                name = name[prefix.Length..];
                break;
            }
        }

        // Enum.TryParse would also take plain numbers.
        foreach (var info in Infos.Values)
        {
            if (info.Format.ToString().Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return info;
            }
        }

        throw new GpuException($"テクスチャの形式「{d3d9Name}」には対応していません。");
    }

    /// <summary>
    /// The format for the pixels of a DDS file. sRGB files are kept as stored: in D3D9 only the sampler state
    /// SRGBTEXTURE decides about decoding. R8 and R8G8 do not exist in D3D9; their missing components read as 1
    /// like those of its other formats.
    /// </summary>
    internal static FormatInfo Get(DdsFormat format) => format switch
    {
        DdsFormat.Bgra8 or DdsFormat.Bgra8Srgb => Get(D3D9Format.A8R8G8B8),
        DdsFormat.Bgrx8 => Get(D3D9Format.X8R8G8B8),
        DdsFormat.Rgba8 or DdsFormat.Rgba8Srgb => Get(D3D9Format.A8B8G8R8),
        DdsFormat.L8 => Get(D3D9Format.L8),
        DdsFormat.A8L8 => Get(D3D9Format.A8L8),
        DdsFormat.R8 => Get(D3D9Format.L8) with { Mapping = OnlyRed },
        DdsFormat.Rg8 => Get(D3D9Format.A8L8) with { Mapping = RedGreen },
        DdsFormat.R16Float => Get(D3D9Format.R16F),
        DdsFormat.Rg16Float => Get(D3D9Format.G16R16F),
        DdsFormat.Rgba16Float => Get(D3D9Format.A16B16G16R16F),
        DdsFormat.R32Float => Get(D3D9Format.R32F),
        DdsFormat.Rgba32Float => Get(D3D9Format.A32B32G32R32F),
        DdsFormat.Bc1 or DdsFormat.Bc1Srgb => Get(D3D9Format.DXT1),
        DdsFormat.Bc2 or DdsFormat.Bc2Srgb => Get(D3D9Format.DXT3),
        DdsFormat.Bc2Premultiplied => Get(D3D9Format.DXT2),
        DdsFormat.Bc3 or DdsFormat.Bc3Srgb => Get(D3D9Format.DXT5),
        DdsFormat.Bc3Premultiplied => Get(D3D9Format.DXT4),
        DdsFormat.Bc4 => Later(D3D9Format.DXT1, Format.BC4_UNorm, OnlyRed),
        DdsFormat.Bc4Signed => Later(D3D9Format.DXT1, Format.BC4_SNorm, OnlyRed),
        DdsFormat.Bc5 => Later(D3D9Format.DXT5, Format.BC5_UNorm, RedGreen),
        DdsFormat.Bc5Signed => Later(D3D9Format.DXT5, Format.BC5_SNorm, RedGreen),
        DdsFormat.Bc6Unsigned => Later(D3D9Format.DXT5, Format.BC6H_Uf16, ShaderComponentMapping.Default),
        DdsFormat.Bc6Signed => Later(D3D9Format.DXT5, Format.BC6H_Sf16, ShaderComponentMapping.Default),
        DdsFormat.Bc7 or DdsFormat.Bc7Srgb => Get(D3D9Format.DXT5) with { Resource = Format.BC7_Typeless, View = Format.BC7_UNorm, SrgbView = Format.BC7_UNorm_SRgb },
        _ => throw new GpuException($"DDSの形式「{format}」には対応していません。"),
    };

    /// <summary>A compressed format that came after D3D9. It has the name of one with blocks of the same size, and no sRGB twin.</summary>
    private static FormatInfo Later(D3D9Format sameSize, Format format, uint mapping) =>
        Get(sameSize) with { Resource = format, View = format, SrgbView = Format.Unknown, Mapping = mapping };

    private static uint Map(Source r, Source g, Source b, Source a) => ShaderComponentMapping.Encode(r, g, b, a);
}
