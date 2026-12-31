namespace FacetStage.Film;

/// <summary>
/// The colours of a film: brightness for each pixel and two colours for each four, as BT.709 has them, from 16 to 235 and 16 to 240. The four are two beside each other in two rows, and the
/// colour lies at the left ones, as programs take it from a film that says nothing else.
/// </summary>
internal static class FilmColours
{
    private const int Bits = 16, Half = 1 << (Bits - 1);

    /// <summary>What red, green and blue give to the brightness, times 2^16. Together exactly 219/255.</summary>
    private const int YRed = 11966, YGreen = 40254, YBlue = 4064;

    /// <summary>And to the two colours. Together 0, so that grey stays grey.</summary>
    private const int CbRed = -6596, CbGreen = -22189, CbBlue = 28785, CrRed = 28785, CrGreen = -26145, CrBlue = -2640;

    /// <summary>The colour of eight pixels is added up: 1, 2, 1 in both rows.</summary>
    private const int SumBits = Bits + 3;

    /// <param name="bgra">The top row first; the opacity does not count.</param>
    /// <param name="nv12">All of the brightness, then the two colours in turn.</param>
    public static void ToNv12(ReadOnlySpan<byte> bgra, int width, int height, Span<byte> nv12)
    {
        for (var y = 0; y < height; y += 2)
        {
            TwoRows(bgra.Slice(y * width * 4, width * 8), width, nv12.Slice(y * width, width * 2), nv12.Slice((height + (y / 2)) * width, width));
        }
    }

    private static void TwoRows(ReadOnlySpan<byte> bgra, int width, Span<byte> bright, Span<byte> colours)
    {
        for (var i = 0; i < width * 2; i++)
        {
            bright[i] = (byte)(((bgra[(i * 4) + 2] * YRed) + (bgra[(i * 4) + 1] * YGreen) + (bgra[i * 4] * YBlue) + (16 << Bits) + Half) >> Bits);
        }

        var row = width * 4;
        for (var x = 0; x < width; x += 2)
        {
            var (at, left) = (x * 4, Math.Max(x - 1, 0) * 4);
            var (red, green, blue) = (Sum(bgra, at + 2, left + 2, row), Sum(bgra, at + 1, left + 1, row), Sum(bgra, at, left, row));
            colours[x] = (byte)(((red * CbRed) + (green * CbGreen) + (blue * CbBlue) + (128 << SumBits) + (Half << 3)) >> SumBits);
            colours[x + 1] = (byte)(((red * CrRed) + (green * CrGreen) + (blue * CrBlue) + (128 << SumBits) + (Half << 3)) >> SumBits);
        }
    }

    private static int Sum(ReadOnlySpan<byte> bgra, int at, int left, int row) => bgra[left] + (2 * bgra[at]) + bgra[at + 4] + bgra[left + row] + (2 * bgra[at + row]) + bgra[at + row + 4];
}
