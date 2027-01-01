using System.Text;
using FacetStage.Formats;

namespace FacetStage.Tests;

public sealed class ImageLoaderTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Expected numbers follow D3DX9_43: each colour is (mantissa + 0.5) * 2^(exponent - 136), also for exponent 0.
    private FloatImage Hdr(string size, params byte[] data) => ImageLoader.LoadHdr(_folder.Write(
        "a.hdr", [.. Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n{size}\n"), .. data]));

    /// <summary>One run-length coded scanline in which all pixels are the same.</summary>
    private static byte[] Line(int width, byte r, byte g, byte b, byte e) =>
        [2, 2, 0, (byte)width, (byte)(128 + width), r, (byte)(128 + width), g, (byte)(128 + width), b, (byte)(128 + width), e];

    private static float[] Texel(int r, int g, int b, int e) =>
        [(r + 0.5f) * MathF.ScaleB(1, e - 136), (g + 0.5f) * MathF.ScaleB(1, e - 136), (b + 0.5f) * MathF.ScaleB(1, e - 136), 1];

    [Fact]
    public void Hdr_AddsHalfAStepToEveryMantissa()
    {
        var image = Hdr("-Y 2 +X 1", [.. Line(1, 128, 64, 32, 131), .. Line(1, 255, 1, 0, 128)]);

        Assert.Equal((1, 2), (image.Width, image.Height));
        Assert.Equal([4.015625f, 2.015625f, 1.015625f, 1f, 0.998046875f, 0.005859375f, 0.001953125f, 1f], image.Rgba);
    }

    [Fact]
    public void Hdr_BlackIsNotExactlyZero()
    {
        // 2^-137, a denormal float.
        Assert.Equal(Texel(0, 0, 0, 0), Hdr("-Y 1 +X 1", Line(1, 0, 0, 0, 0)).Rgba);
    }

    [Fact]
    public void Hdr_ExposureDivides_AllLinesTogether()
    {
        var path = _folder.Write("a.hdr", [.. "#?RADIANCE\nEXPOSURE=3\nFORMAT=32-bit_rle_rgbe\nEXPOSURE= 0.7\n\n-Y 1 +X 1\n"u8, .. Line(1, 10, 20, 30, 136)]);
        var scale = 1f / (3f * 0.7f);

        Assert.Equal([10.5f * scale, 20.5f * scale, 30.5f * scale, 1f], ImageLoader.LoadHdr(path).Rgba);
    }

    [Fact]
    public void Hdr_FlatScanline_LosesItsFirstPixel_AsInD3dx()
    {
        // D3DX9 reads the first 4 bytes as a run-length marker and does not go back. The last texel is left unfilled.
        var image = Hdr("-Y 2 +X 3", [1, 1, 1, 136, 2, 2, 2, 136, 3, 3, 3, 136, 4, 4, 4, 136, 5, 5, 5, 136, 6, 6, 6, 136]);

        Assert.Equal([.. Texel(2, 2, 2, 136), .. Texel(3, 3, 3, 136), .. Texel(0, 0, 0, 0), .. Texel(5, 5, 5, 136), .. Texel(6, 6, 6, 136), .. Texel(0, 0, 0, 0)], image.Rgba);
    }

    [Fact]
    public void Hdr_OldRunLength_RepeatsThePreviousPixel()
    {
        // (1,1,1,n) repeats; the pixel that was taken for the marker is what the first run repeats.
        var image = Hdr("-Y 1 +X 8", [9, 9, 9, 136, 1, 1, 1, 2, 5, 5, 5, 136, 1, 1, 1, 3, 7, 7, 7, 136, .. new byte[12]]);

        float[] nine = Texel(9, 9, 9, 136), five = Texel(5, 5, 5, 136);
        Assert.Equal([.. nine, .. nine, .. five, .. five, .. five, .. five, .. Texel(7, 7, 7, 136), .. Texel(0, 0, 0, 0)], image.Rgba);
    }

    [Fact]
    public void Hdr_RunLengthScanline_WithAnEmptyCode_AndLiterals()
    {
        // Width 2: D3DX9 takes the marker at any width, and a count of 0 does nothing.
        var image = Hdr("-Y 1 +X 2", [2, 2, 0, 2, 0, 2, 10, 11, 130, 20, 130, 30, 130, 136]);

        Assert.Equal([.. Texel(10, 20, 30, 136), .. Texel(11, 20, 30, 136)], image.Rgba);
    }

    [Theory]
    [InlineData(2, 9)]
    [InlineData(9, 2)]
    public void Hdr_OneTwoInTheFirstBytes_IsARunLengthMarker(byte first, byte second)
    {
        // Width 1: with the width in bytes 3 and 4 it is read as runs, anything else is an error.
        var image = Hdr("-Y 1 +X 1", [first, second, 0, 1, .. Line(1, 4, 5, 6, 136)[4..]]);

        Assert.Equal(Texel(4, 5, 6, 136), image.Rgba);
        Assert.Throws<FormatException>(() => Hdr("-Y 1 +X 1", first, second, 30, 136));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    public void Hdr_CutShort_SaysSoInJapanese(int missing)
    {
        var line = Line(4, 1, 2, 3, 136);

        var error = Assert.Throws<FormatException>(() => Hdr("-Y 1 +X 4", line[..^missing]));

        Assert.Contains("ファイルが途中で切れています", error.Message);
    }

    [Theory]
    [InlineData("#?RGBE\nFORMAT=32-bit_rle_rgbe\n\n")]
    [InlineData("#?RADIANCE\n\n")]
    [InlineData("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\r\n\n")]
    [InlineData("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\nEXPOSURE=2x\n\n")]
    [InlineData("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\nFORMAT=other\n\n")]
    [InlineData("#?RADIANCE\nFORMAT=other\nFORMAT=32-bit_rle_rgbe\n\n")]
    [InlineData("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\nFORMAT=\n\n")]
    public void Hdr_HeadersD3dxRefuses_AreRefused(string header)
    {
        var path = _folder.Write("a.hdr", [.. Encoding.ASCII.GetBytes(header + "-Y 1 +X 1\n"), .. Line(1, 1, 2, 3, 136)]);

        Assert.Throws<FormatException>(() => ImageLoader.LoadHdr(path));
    }

    [Fact]
    public void Hdr_SeveralGoodFormatLines_AreRead()
    {
        var path = _folder.Write("a.hdr", [.. "#?RADIANCE\nFORMAT=32-bit_rle_rgbe\nformat=other\nFORMAT=32-bit_rle_xyze\n\n-Y 1 +X 1\n"u8, .. Line(1, 1, 2, 3, 136)]);

        Assert.Equal(1, ImageLoader.LoadHdr(path).Width);
    }

    [Fact]
    public void TooLargeForTheMemory_IsAnErrorOfTheFile()
    {
        var path = _folder.Write("a.png", []);

        var error = Assert.Throws<FormatException>(() => ImageLoader.Decode<int>(path, _ => throw new OutOfMemoryException()));

        Assert.Contains("メモリに入りません", error.Message);
    }

    [Fact]
    public void Hdr_RayMmdBrdf_EqualsD3dx9()
    {
        var image = ImageLoader.LoadHdr(TestPaths.Require("ray:Shader/textures/BRDF.hdr"));

        // Measured with D3DXCreateTextureFromFileExW of D3DX9_43.dll. (255,244) has no mantissa of 128 or more.
        (int X, int Y, float R, float G, float B)[] expected =
        [
            (0, 0, 0.591796875f, 0.021484375f, 0.001953125f),
            (255, 0, 0.3095703125f, 0.0009765625f, 0.0009765625f),
            (0, 255, 0.009765625f, 0.958984375f, 0.001953125f),
            (128, 128, 0.833984375f, 0.021484375f, 0.001953125f),
            (255, 244, 0.99609375f, 0.00390625f, 0.00390625f),
        ];
        Assert.Equal((256, 256), (image.Width, image.Height));
        foreach (var (x, y, r, g, b) in expected)
        {
            Assert.Equal([r, g, b, 1f], image.Rgba.AsSpan(4 * (256 * y + x), 4).ToArray());
        }
    }

    [Fact]
    public void Gif_GivesTheFirstFrame()
    {
        // 1x1 with two frames: red, then blue.
        byte[] frame(byte pixel) => [0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, (byte)(0x44 | (pixel << 3)), 1, 0];
        byte[] bytes = [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 255, 0, 0, 0, 0, 255, .. frame(0), .. frame(1), 0x3B];

        var image = ImageLoader.Load(_folder.Write("a.gif", bytes));

        Assert.Equal([255, 0, 0, 255], image.Rgba);
    }

    [Fact]
    public void BrokenFiles_AreFormatExceptions()
    {
        var broken = _folder.Write("壊れ.png", [1, 2, 3, 4]);

        Assert.Contains("壊れ.png", Assert.Throws<FormatException>(() => ImageLoader.Load(broken)).Message);
        Assert.Throws<FormatException>(() => ImageLoader.LoadHdr(broken));
        Assert.Throws<FormatException>(() => DdsLoader.Load(broken));
    }

    [Fact]
    public void Hdr_ThroughLoad_IsRefused()
    {
        var path = _folder.Write("a.hdr", Encoding.ASCII.GetBytes("#?RADIANCE\n\n-Y 1 +X 1\n\0\0\0\0"));

        Assert.Throws<FormatException>(() => ImageLoader.Load(path));
    }

    [Theory]
    [InlineData(0x20000u, 8u, 0xFFu, 0u, 0u, 0u, DdsFormat.L8)]
    [InlineData(0x20001u, 16u, 0xFFu, 0u, 0u, 0xFF00u, DdsFormat.A8L8)]
    [InlineData(0x40u, 8u, 0xFFu, 0u, 0u, 0u, DdsFormat.R8)]
    [InlineData(0x40u, 16u, 0xFFu, 0xFF00u, 0u, 0u, DdsFormat.Rg8)]
    public void Dds_LuminanceIsNotRed(uint flags, uint bits, uint r, uint g, uint b, uint a, DdsFormat expected)
    {
        var bytes = Dds(2, 2, 1, flags, "\0\0\0\0", (int)(bits / 8 * 4));
        uint[] masks = [bits, r, g, b, a];
        for (var i = 0; i < masks.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(88 + 4 * i), masks[i]);
        }

        var dds = DdsLoader.Load(_folder.Write("a.dds", bytes));

        Assert.Equal((expected, (int)bits / 4), (dds.Format, dds.Mips[0].RowPitch));
    }

    /// <summary>Without rounding rows up, as in the files of effects. DirectX 12 has no such format, so it gets a fourth byte.</summary>
    [Theory]
    [InlineData(0xFF0000u, 0xFFu, DdsFormat.Bgra8)]
    [InlineData(0xFFu, 0xFF0000u, DdsFormat.Rgba8)]
    public void Dds_24Bits(uint r, uint b, DdsFormat expected)
    {
        var bytes = Dds(3, 2, 2, 0x40, "\0\0\0\0", (6 + 1) * 3);
        uint[] masks = [24, r, 0xFF00, b, 0];
        for (var i = 0; i < masks.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(88 + 4 * i), masks[i]);
        }

        for (var i = 128; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(i - 127);
        }

        var dds = DdsLoader.Load(_folder.Write("a.dds", bytes));

        Assert.Equal(expected, dds.Format);
        Assert.Equal([(3, 2, 12), (1, 1, 4)], dds.Mips.Select(m => (m.Width, m.Height, m.RowPitch)));
        Assert.Equal([1, 2, 3, 255, 4, 5, 6, 255, 7, 8, 9, 255, 10, 11, 12, 255, 13, 14, 15, 255, 16, 17, 18, 255], dds.Mips[0].Data);
        Assert.Equal([19, 20, 21, 255], dds.Mips[1].Data);
        Assert.Throws<FormatException>(() => DdsLoader.Load(_folder.Write("b.dds", bytes[..^1])));
    }

    private static byte[] Dds(uint width, uint height, uint mips, uint flags, string fourCc, int dataLength, params uint[] dx10)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("DDS "u8);
        w.Write(124);
        w.Write(0x1007);
        w.Write(height);
        w.Write(width);
        w.Write(0);
        w.Write(0);
        w.Write(mips);
        w.Write(new byte[44]);
        w.Write(32);
        w.Write(flags);
        w.Write(Encoding.ASCII.GetBytes(fourCc));
        w.Write(new byte[40]);
        foreach (var value in dx10)
        {
            w.Write(value);
        }

        w.Write(new byte[dataLength]);
        return stream.ToArray();
    }

    [Fact]
    public void Dds_Dx10Header()
    {
        // DXGI_FORMAT_R16G16B16A16_FLOAT (10), 2D, one array slice, three mips down to 1x1.
        var dds = DdsLoader.Load(_folder.Write("a.dds", Dds(4, 2, 3, 0x4, "DX10", 64 + 16 + 8, 10, 3, 0, 1, 0)));

        Assert.Equal(DdsFormat.Rgba16Float, dds.Format);
        Assert.Equal([(4, 2, 32), (2, 1, 16), (1, 1, 8)], dds.Mips.Select(m => (m.Width, m.Height, m.RowPitch)));
    }

    [Theory]
    [InlineData(4u, 4u, 1u, "DXT1", 7)]
    [InlineData(4u, 4u, 1u, "RXGB", 16)]
    [InlineData(65536u, 65536u, 1u, "q\0\0\0", 8)]
    [InlineData(4u, 4u, 1u, "q\0\0\0", 8)]
    [InlineData(4u, 4u, 40u, "q\0\0\0", 128)]
    [InlineData(0u, 4u, 1u, "q\0\0\0", 0)]
    public void Dds_Invalid(uint width, uint height, uint mips, string fourCc, int dataLength)
    {
        var path = _folder.Write("a.dds", Dds(width, height, mips, 0x4, fourCc, dataLength));

        Assert.Throws<FormatException>(() => DdsLoader.Load(path));
    }
}
