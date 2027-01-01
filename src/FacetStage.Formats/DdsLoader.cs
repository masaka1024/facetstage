using System.Buffers.Binary;

namespace FacetStage.Formats;

/// <summary>
/// Reads DDS textures and keeps their pixel data as stored, mip by mip. Where a plain texture is wanted it takes the first side or
/// layer of cube maps and volumes, as D3DX does.
/// </summary>
public static class DdsLoader
{
    private const int HeaderSize = 128;
    private const int Dx10HeaderSize = 20;
    private const int MaxSize = 16384;
    private const int MaxDepth = 2048;
    public const int CubeSides = 6;

    // Of the last field of the DX10 header.
    private const uint AlphaModeMask = 0x7;
    private const uint PremultipliedAlpha = 2;

    // Of the field caps2.
    private const uint CubeFlag = 0x200;
    private const uint AllSides = 0xFC00;
    private const uint VolumeFlag = 0x200000;

    /// <param name="shape">What is wanted. A file of another kind is refused, except for a picture.</param>
    public static DdsData Load(string path, DdsShape shape = DdsShape.Picture)
    {
        try
        {
            return Parse(WholeFile.Read(path), shape);
        }
        catch (FormatException error)
        {
            throw new FormatException($"「{path}」を読めません。DDS: {error.Message}", error);
        }
    }

    private static DdsData Parse(byte[] data, DdsShape shape)
    {
        uint Field(int offset) => offset + 4 <= data.Length
            ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset))
            : throw new FormatException("ヘッダーが途中で終わっています。");

        if (data.Length < HeaderSize || !data.AsSpan(0, 4).SequenceEqual("DDS "u8) || Field(4) != 124)
        {
            throw new FormatException("DDSファイルではありません。");
        }

        var height = Field(12);
        var width = Field(16);
        var mips = Math.Max(Field(28), 1);
        if (width is 0 or > MaxSize || height is 0 or > MaxSize)
        {
            throw new FormatException($"大きさ {width}x{height} は扱えません。");
        }

        // Three colours (0x40), no fourCC (0x4) and no luminance (0x20000). DirectX 12 has no format with three bytes.
        if ((Field(80) & 0x20044) == 0x40 && Field(88) == 24 && Field(96) == 0xFF00 && (Field(92), Field(100)) is (0xFF0000, 0xFF) or (0xFF, 0xFF0000))
        {
            data = WithFourthByte(data);
        }

        var isCube = (Field(112) & CubeFlag) != 0;
        var isVolume = (Field(112) & VolumeFlag) != 0;
        if (isCube && (Field(112) & AllSides) != AllSides)
        {
            throw new FormatException("キューブマップの6つの面がそろっていません。");
        }

        // The fourCC only means something when flag 0x4 is set; some of ray-mmd's
        // uncompressed files have "DX10" there without having a DX10 header.
        var offset = HeaderSize;
        var warnings = new List<string>();
        DdsFormat format;
        if ((Field(80) & 0x4) == 0)
        {
            format = MaskFormat(Field(80), Field(88), Field(92), Field(96), Field(100), Field(104));
        }
        else if (data.AsSpan(84, 4).SequenceEqual("DX10"u8))
        {
            // 3 = 2D texture, 4 = volume; a single array slice.
            var dimension = Field(HeaderSize + 4);
            if (dimension is not (3 or 4) || Field(HeaderSize + 12) > 1)
            {
                throw new FormatException("1次元のテクスチャと、複数枚をまとめたものには対応していません。");
            }

            isVolume |= dimension == 4;
            isCube |= (Field(HeaderSize + 8) & 0x4) != 0;
            format = DxgiFormat(Field(HeaderSize));
            if ((Field(HeaderSize + 16) & AlphaModeMask) == PremultipliedAlpha)
            {
                switch (format)
                {
                    case DdsFormat.Bc2 or DdsFormat.Bc2Srgb:
                        format = DdsFormat.Bc2Premultiplied;
                        break;
                    case DdsFormat.Bc3 or DdsFormat.Bc3Srgb:
                        format = DdsFormat.Bc3Premultiplied;
                        break;
                    default:
                        warnings.Add("色に不透明度を掛けた形で保存されているため、透ける所が暗く見えることがあります。");
                        break;
                }
            }

            offset += Dx10HeaderSize;
        }
        else
        {
            format = Field(84) switch
            {
                111 => DdsFormat.R16Float,
                112 => DdsFormat.Rg16Float,
                113 => DdsFormat.Rgba16Float,
                114 => DdsFormat.R32Float,
                116 => DdsFormat.Rgba32Float,
                0x31545844 => DdsFormat.Bc1, // "DXT1" and so on, from the lowest byte
                0x32545844 => DdsFormat.Bc2Premultiplied,
                0x33545844 => DdsFormat.Bc2,
                0x34545844 => DdsFormat.Bc3Premultiplied,
                0x35545844 => DdsFormat.Bc3,
                0x31495441 or 0x55344342 => DdsFormat.Bc4, // ATI1, BC4U
                0x53344342 => DdsFormat.Bc4Signed,
                0x32495441 or 0x55354342 => DdsFormat.Bc5, // ATI2, BC5U
                0x53354342 => DdsFormat.Bc5Signed,
                var other => throw new FormatException($"対応していない形式です（fourCC 0x{other:X8}）。"),
            };
        }

        if ((shape == DdsShape.Cube && !isCube) || (shape == DdsShape.Volume && !isVolume))
        {
            throw new FormatException(shape == DdsShape.Cube ? "キューブマップではありません。" : "3Dテクスチャではありません。");
        }

        var depth = isVolume ? Field(24) : 1;
        if (depth is 0 or > MaxDepth || (isCube && (isVolume || width != height)))
        {
            throw new FormatException($"キューブマップか3Dテクスチャの大きさ {width}x{height}x{depth} が不正です。");
        }

        if (mips > 1 + (uint)Math.Log2(Math.Max(Math.Max(width, height), depth)))
        {
            throw new FormatException($"ミップの段数 {mips} が不正です。");
        }

        var (blockSize, blockBytes) = Block(format);
        int RowBytes(int columns) => (columns + blockSize - 1) / blockSize * blockBytes;
        int Rows(int rows) => (rows + blockSize - 1) / blockSize;

        if (!PictureLimit.Allows(RowBytes((int)width), Rows((int)height)))
        {
            throw new FormatException($"大きさ {width}x{height} は、この形式では扱えません。");
        }

        // The sides stand one after the other, each with all its levels.
        var levels = new List<DdsMip>();
        long start = offset;
        for (var i = 0; i < mips; i++)
        {
            Take(i);
        }

        var side = start - offset;
        if (isCube && side * (CubeSides - 1) > data.Length - start)
        {
            throw new FormatException("キューブマップのデータが足りません。");
        }

        for (var i = 0; shape == DdsShape.Cube && i < mips * (CubeSides - 1); i++)
        {
            Take(i % (int)mips);
        }

        if (shape == DdsShape.Picture && (isCube || isVolume))
        {
            warnings.Add(isCube ? "キューブマップなので、最初の面だけを使います。" : "3Dテクスチャなので、最初の1枚だけを使います。");
        }

        return new DdsData((int)width, (int)height, format, [.. levels])
        {
            Shape = shape,
            Depth = shape == DdsShape.Volume ? (int)depth : 1,
            Warnings = [.. warnings],
        };

        void Take(int i)
        {
            var (w, h, layers) = (Math.Max((int)width >> i, 1), Math.Max((int)height >> i, 1), Math.Max((int)depth >> i, 1));
            var size = (long)RowBytes(w) * Rows(h);
            if (size * layers > data.Length - start)
            {
                throw new FormatException($"{i + 1}段目のデータが足りません。");
            }

            // A deep volume can have more levels than its layers have sizes.
            if (i == 0 || shape == DdsShape.Volume || Math.Max(width, height) >> i > 0)
            {
                levels.Add(new DdsMip(w, h, RowBytes(w), data.AsSpan((int)start, (int)(shape == DdsShape.Volume ? size * layers : size)).ToArray()));
            }

            start += size * layers;
        }
    }

    /// <summary>The same file with 32 bits for each pixel instead of 24, all of them opaque.</summary>
    private static byte[] WithFourthByte(byte[] data)
    {
        var count = (data.Length - HeaderSize) / 3;
        if (count > (Array.MaxLength - HeaderSize) / 4)
        {
            throw new FormatException("ファイルが大きすぎます。");
        }

        var result = new byte[HeaderSize + (count * 4)];
        data.AsSpan(0, HeaderSize).CopyTo(result);
        result[80] |= 0x1;
        result[88] = 32;
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(104), 0xFF000000);
        for (var i = 0; i < count; i++)
        {
            data.AsSpan(HeaderSize + (i * 3), 3).CopyTo(result.AsSpan(HeaderSize + (i * 4)));
            result[HeaderSize + (i * 4) + 3] = 0xFF;
        }

        return result;
    }

    private static DdsFormat MaskFormat(uint flags, uint bits, uint r, uint g, uint b, uint a)
    {
        // Without an alpha flag (0x1) or alpha-only flag (0x2) the alpha mask means nothing.
        if ((flags & 0x3) == 0)
        {
            a = 0;
        }

        // Luminance spreads to red, green and blue when sampled, so it is not the same as R8 / R8G8.
        if ((flags & 0x20000) != 0)
        {
            return (bits, r, a) switch
            {
                (8, 0xFF, 0) => DdsFormat.L8,
                (16, 0x00FF, 0xFF00) => DdsFormat.A8L8,
                _ => throw new FormatException($"対応していない輝度形式です（{bits}ビット、マスク {r:X8} {a:X8}）。"),
            };
        }

        return (bits, r, g, b, a) switch
        {
            (32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000) => DdsFormat.Bgra8,
            (32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0) => DdsFormat.Bgrx8,
            (32, 0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000) => DdsFormat.Rgba8,
            (16, 0x00FF, 0xFF00, 0, 0) => DdsFormat.Rg8,
            (8, 0xFF, 0, 0, 0) => DdsFormat.R8,
            _ => throw new FormatException($"対応していない形式です（{bits}ビット、マスク {r:X8} {g:X8} {b:X8} {a:X8}）。"),
        };
    }

    private static DdsFormat DxgiFormat(uint format) => format switch
    {
        2 => DdsFormat.Rgba32Float,
        10 => DdsFormat.Rgba16Float,
        28 => DdsFormat.Rgba8,
        29 => DdsFormat.Rgba8Srgb,
        34 => DdsFormat.Rg16Float,
        41 => DdsFormat.R32Float,
        49 => DdsFormat.Rg8,
        54 => DdsFormat.R16Float,
        61 => DdsFormat.R8,
        71 => DdsFormat.Bc1,
        72 => DdsFormat.Bc1Srgb,
        74 => DdsFormat.Bc2,
        75 => DdsFormat.Bc2Srgb,
        77 => DdsFormat.Bc3,
        78 => DdsFormat.Bc3Srgb,
        80 => DdsFormat.Bc4,
        81 => DdsFormat.Bc4Signed,
        83 => DdsFormat.Bc5,
        84 => DdsFormat.Bc5Signed,
        87 => DdsFormat.Bgra8,
        88 => DdsFormat.Bgrx8,
        91 => DdsFormat.Bgra8Srgb,
        95 => DdsFormat.Bc6Unsigned,
        96 => DdsFormat.Bc6Signed,
        98 => DdsFormat.Bc7,
        99 => DdsFormat.Bc7Srgb,
        _ => throw new FormatException($"対応していない形式です（DXGI {format}）。"),
    };

    /// <summary>Side of a block in pixels, and its bytes. Without compression every pixel is one.</summary>
    private static (int Size, int Bytes) Block(DdsFormat format) => format switch
    {
        DdsFormat.R8 or DdsFormat.L8 => (1, 1),
        DdsFormat.Rg8 or DdsFormat.A8L8 or DdsFormat.R16Float => (1, 2),
        DdsFormat.Rgba16Float => (1, 8),
        DdsFormat.Rgba32Float => (1, 16),
        DdsFormat.Bc1 or DdsFormat.Bc1Srgb or DdsFormat.Bc4 or DdsFormat.Bc4Signed => (4, 8),
        >= DdsFormat.Bc1 => (4, 16),
        _ => (1, 4),
    };
}
