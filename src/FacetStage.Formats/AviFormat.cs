using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace FacetStage.Formats;

/// <summary>The pictures of a film: <paramref name="Rate"/> / <paramref name="Scale"/> of them in a second.</summary>
/// <param name="Height">Always positive, also when the rows begin at the top (then it is negative in <paramref name="Format"/>).</param>
/// <param name="Compression">0 for none, else four letters, see <see cref="AviFormat.Code"/>.</param>
/// <param name="Format">Windows' BITMAPINFOHEADER and what follows it: colours, or what the codec has to know.</param>
public sealed record AviVideo(int Width, int Height, int BitsPerPixel, uint Compression, ImmutableArray<byte> Format, int Rate, int Scale)
{
    /// <summary>Pictures without compression: blue, green, red and with 32 bits the opacity; the bottom row first, as MMD writes them.</summary>
    public static AviVideo Uncompressed(int width, int height, int bitsPerPixel, int rate, int scale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var format = new byte[AviFormat.HeaderSize];
        BinaryPrimitives.WriteInt32LittleEndian(format, format.Length);
        BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(8), height);
        format[12] = 1;    // planes
        format[14] = (byte)bitsPerPixel;
        BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(20), checked((int)(AviFormat.RowSize(width, bitsPerPixel) * height)));
        return new AviVideo(width, height, bitsPerPixel, 0, ImmutableCollectionsMarshal.AsImmutableArray(format), rate, scale);
    }
}

/// <summary>What the writer and the reader of AVI files have in common.</summary>
public static class AviFormat
{
    /// <summary>Of a BITMAPINFOHEADER.</summary>
    public const int HeaderSize = 40;

    /// <summary>A file consists of parts that are not larger than this, so that any program can count within one.</summary>
    internal const long SegmentSize = 1L << 30;

    /// <summary>The flag of a key picture in the old index. In the new one a set <see cref="NoKey"/> says the opposite.</summary>
    internal const uint OldKey = 0x10, NoKey = 0x80000000;

    /// <summary>The number that four letters are in a file.</summary>
    public static uint Code(string letters) =>
        letters.Length == 4 && letters.All(char.IsAscii) ? (uint)(letters[0] | (letters[1] << 8) | (letters[2] << 16) | (letters[3] << 24)) : throw new ArgumentException("Four letters.", nameof(letters));

    /// <summary>The four letters of a number, or the number when it has none.</summary>
    public static string Name(uint code) =>
        IsName(code) ? string.Create(4, code, (text, value) =>
        {
            for (var i = 0; i < 4; i++)
            {
                text[i] = (char)(byte)(value >> (i * 8));
            }
        }) : $"0x{code:X}";

    internal static bool IsName(uint code) => (byte)code is >= 32 and < 127 && (byte)(code >> 8) is >= 32 and < 127 && (byte)(code >> 16) is >= 32 and < 127 && (byte)(code >> 24) is >= 32 and < 127;

    /// <summary>Rows without compression end at a multiple of 4 bytes.</summary>
    public static long RowSize(int width, int bitsPerPixel) => (((long)width * bitsPerPixel) + 31) / 32 * 4;

    /// <summary>The bytes of a picture without compression.</summary>
    public static int PictureSize(AviVideo video) => checked((int)(RowSize(video.Width, video.BitsPerPixel) * video.Height));
}
