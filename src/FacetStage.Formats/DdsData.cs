namespace FacetStage.Formats;

/// <summary>Pixel formats as stored in the file (component order from the lowest byte).</summary>
public enum DdsFormat
{
    Bgra8, Bgrx8, Rgba8, Rgba8Srgb, Bgra8Srgb,
    R8, Rg8,
    /// <summary>One byte of luminance: samples as (L, L, L, 1).</summary>
    L8,
    /// <summary>Luminance then alpha: samples as (L, L, L, A).</summary>
    A8L8,
    R16Float, Rg16Float, Rgba16Float,
    R32Float, Rgba32Float,

    // In blocks of 4x4 pixels, also called DXT1, DXT3 and DXT5, then ATI1 and ATI2.
    Bc1, Bc1Srgb, Bc2, Bc2Srgb, Bc3, Bc3Srgb,
    /// <summary>DXT2: the colours have been multiplied by alpha.</summary>
    Bc2Premultiplied,
    /// <summary>DXT4, likewise.</summary>
    Bc3Premultiplied,
    /// <summary>Only red.</summary>
    Bc4, Bc4Signed,
    /// <summary>Red and green.</summary>
    Bc5, Bc5Signed,
    /// <summary>Half floats without alpha.</summary>
    Bc6Unsigned, Bc6Signed,
    Bc7, Bc7Srgb,
}

/// <summary>One level. For compressed formats a row is one of blocks.</summary>
public sealed record DdsMip(int Width, int Height, int RowPitch, byte[] Data);

/// <summary>What a DDS file is read as.</summary>
public enum DdsShape { Picture, Cube, Volume }

/// <param name="Mips">
/// Of a cube all levels of one side after the other, the sides in the order of the file: right, left, top, bottom, front, back. A level of a volume has all its layers, one after the other.
/// </param>
public sealed record DdsData(int Width, int Height, DdsFormat Format, DdsMip[] Mips)
{
    public DdsShape Shape { get; init; }

    /// <summary>The layers of the first level of a volume, otherwise 1. Each further level has half as many.</summary>
    public int Depth { get; init; } = 1;

    /// <summary>For the user: what of the file is left out or may look wrong.</summary>
    public string[] Warnings { get; init; } = [];
}
