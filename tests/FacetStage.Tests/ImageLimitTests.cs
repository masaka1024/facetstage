using System.Buffers.Binary;
using System.Text;
using FacetStage.Formats;
using static FacetStage.Tests.TestImageFiles;

namespace FacetStage.Tests;

/// <summary>Truncated and oversized pictures must be refused before memory is spent on them.</summary>
public sealed class ImageLimitTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    public static TheoryData<string> Kinds => new(All.Keys);

    private void Load(string kind, byte[] bytes)
    {
        var path = _folder.Write("a." + kind.Split('-')[0], bytes);
        if (kind.StartsWith("hdr", StringComparison.Ordinal))
        {
            ImageLoader.LoadHdr(path);
        }
        else
        {
            ImageLoader.Load(path);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void WholeFile_Loads(string kind) => Load(kind, All[kind](16, 9));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryTruncation_IsAFormatException(string kind)
    {
        var bytes = All[kind](16, 9);

        // A PNG needs its whole IEND chunk and a JPEG its end marker; every other file ends with pixel data.
        // A GIF is read up to the end of its first frame, so only its trailer byte may be missing.
        var needed = kind == "gif" ? bytes.Length - 1 : bytes.Length;
        for (var length = 0; length < needed; length++)
        {
            var error = Record.Exception(() => Load(kind, bytes[..length]));
            Assert.True(error is FormatException, $"{kind} cut at {length} of {bytes.Length}: {error?.Message ?? "loaded"}");
        }
    }

    [Theory]
    [InlineData("bmp", 8000, 8000)]
    [InlineData("tga", 8000, 8000)]
    [InlineData("tga-rle", 8000, 8000)]
    [InlineData("tga-palette", 8000, 8000)]
    [InlineData("hdr", 8000, 8000)]
    [InlineData("hdr-flat", 8000, 8000)]
    [InlineData("png", 8000, 8000)]
    [InlineData("jpg", 65535, 65535)]
    [InlineData("gif", 65535, 65535)]
    [InlineData("bmp", 16384, 16384)]
    [InlineData("png", 30000, 30000)]
    public void HugeSizeInSmallFile_DoesNotAllocate(string kind, int width, int height)
    {
        // The headers of a 16x9 picture with another size written into them.
        var bytes = Resize(kind, All[kind](16, 9), width, height);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Record.Exception(() => Load(kind, bytes));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 10_000_000, $"{allocated} bytes allocated");
        // A JPEG, PNG or GIF can be small and still hold a large picture: only the pixel limit refuses those.
        if (kind is not ("png" or "jpg" or "gif") || (long)width * height > 16384L * 8192)
        {
            Assert.IsType<FormatException>(error);
        }
    }

    /// <summary>
    /// One level must stay below 2 GB, the longest array, with its rows as DX12 wants them. The files are only headers: a size
    /// that is allowed fails because nothing follows.
    /// </summary>
    [Theory]
    [InlineData(16380, 8192, true)]
    [InlineData(16381, 8192, false)]
    [InlineData(16384, 8192, false)]
    [InlineData(8192, 16383, true)]
    [InlineData(8192, 16384, false)]
    public void FloatPictures_StayBelowTwoGigabytes(int width, int height, bool isAllowed)
    {
        var hdr = Assert.Throws<FormatException>(() => Load("hdr", Resize("hdr", All["hdr"](16, 9), width, height)));
        var dds = Assert.Throws<FormatException>(() => DdsLoader.Load(_folder.Write("a.dds", FloatDds(width, height))));

        Assert.Contains(isAllowed ? "対応していない形式か" : $"{width}x{height}", hdr.Message);
        Assert.Contains(isAllowed ? "データが足りません" : $"{width}x{height}", dds.Message);
    }

    /// <summary>Header of a DDS with four floats per pixel (fourCC 116).</summary>
    private static byte[] FloatDds(int width, int height)
    {
        var bytes = new byte[128];
        foreach (var (offset, value) in new[] { (0, 0x20534444), (4, 124), (12, height), (16, width), (80, 4), (84, 116) })
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
        }

        return bytes;
    }

    [Fact]
    public void Png_WithTooFewPixelsInWholeChunks_IsRefused()
    {
        // Complete chunks, but the compressed data is for 16x9 while the header asks for 16x10.
        var bytes = Resize("png", All["png"](16, 9), 16, 10);

        Assert.Throws<FormatException>(() => Load("png", bytes));
    }

    [Fact]
    public void RleBmp_IsRefused()
    {
        var bytes = All["bmp"](16, 9);
        bytes[30] = 1;

        Assert.Throws<FormatException>(() => Load("bmp", bytes));
    }

    [Fact]
    public void BmpWithoutTheLastRowsPadding_Loads()
    {
        // 3 pixels of 24 bits make 9 bytes a row, padded to 12.
        var bytes = All["bmp"](3, 2);

        Load("bmp", bytes[..^3]);
    }
}
