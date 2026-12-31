using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>
/// Our own picture for backgrounds. Its fields differ in colour, so a program finds from any part of it where it lies, how large it is, and whether it is turned over; the corner
/// fields are red, green, blue and yellow. Its number, that of a picture in a film, stands in the middle in digits, and twice as a bar code.
/// </summary>
public static class GridPicture
{
    public const int Columns = 8, Rows = 6;

    /// <summary>The bar code begins with magenta and ends with cyan; between them are the bits, white for 1, the highest first.</summary>
    public const int Bits = 8, CodeCells = Bits + 2, CodeFirstColumn = 2, CodeColumns = 4;

    /// <summary>The part of its row that the bar code takes, from the top.</summary>
    public const double CodeTop = 0.3, CodeBottom = 0.7;

    /// <summary>The columns from this one on let half through, the last two everything, if a picture has opacity. The bar codes never do.</summary>
    public const int FirstHalfClear = 4, FirstClear = 6;

    public static readonly int[] CodeRows = [1, 4];

    public static readonly (byte Red, byte Green, byte Blue) Begin = (255, 0, 255), End = (0, 255, 255);

    /// <summary>From the left above to the right below.</summary>
    public static readonly (byte Red, byte Green, byte Blue)[] Corners = [(255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0)];

    private static readonly string[] Digits =
        ["111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001", "111100111001111", "111100111101111", "111001010010010", "111101111101111", "111101111001111"];

    /// <summary>Of a field that is no corner: red says the column, green the row, and blue changes like a chessboard.</summary>
    public static (byte Red, byte Green, byte Blue) ColorOf(int column, int row) =>
        ((byte)(40 + (24 * column)), (byte)(50 + (30 * row)), (byte)((column + row) % 2 == 0 ? 60 : 160));

    /// <param name="width">A multiple of 40, so that every field and every bar has whole pixels.</param>
    /// <param name="number">From 0 to 255.</param>
    /// <param name="hasOpacity">Whether the right half lets something through.</param>
    public static Image Draw(int width, int height, int number, bool hasOpacity = false)
    {
        if (width % 40 != 0 || height % (Rows * 5) != 0 || number is < 0 or >= 1 << Bits)
        {
            throw new ArgumentException($"{width}x{height}, {number}");
        }

        var (fieldWidth, fieldHeight) = (width / Columns, height / Rows);
        var pixels = new byte[width * height * 4];
        for (var row = 0; row < Rows; row++)
        {
            for (var column = 0; column < Columns; column++)
            {
                var isCorner = (row is 0 or Rows - 1) && (column is 0 or Columns - 1);
                var color = isCorner ? Corners[(row == 0 ? 0 : 2) + (column == 0 ? 0 : 1)] : ColorOf(column, row);
                var opacity = !hasOpacity || column < FirstHalfClear ? 255 : column < FirstClear ? 128 : 0;
                Fill(column * fieldWidth, row * fieldHeight, fieldWidth, fieldHeight, color, (byte)opacity);
                if (!isCorner && !CodeRows.Contains(row) && (row is not (2 or 3) || column is not (3 or 4)))
                {
                    var size = Math.Max(1, fieldWidth / 20);
                    Write([column, row], (column * fieldWidth) + ((fieldWidth - (7 * size)) / 2), (row * fieldHeight) + ((fieldHeight - (5 * size)) / 2), size);
                }
            }
        }

        var large = Math.Min(fieldWidth * 2 / 12, fieldHeight * 2 / 7);
        Write([number / 100, number / 10 % 10, number % 10], (width - (11 * large)) / 2, (height - (5 * large)) / 2, large);
        var bar = CodeColumns * fieldWidth / CodeCells;
        foreach (var row in CodeRows)
        {
            for (var i = 0; i < CodeCells; i++)
            {
                var color = i == 0 ? Begin : i == CodeCells - 1 ? End : (number >> (Bits - i) & 1) != 0 ? ((byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0);
                var top = (int)Math.Round((row + CodeTop) * fieldHeight);
                Fill((CodeFirstColumn * fieldWidth) + (i * bar), top, bar, (int)Math.Round((row + CodeBottom) * fieldHeight) - top, color, 255);
            }
        }

        return new Image(width, height, pixels);

        void Fill(int left, int top, int w, int h, (byte Red, byte Green, byte Blue) color, byte opacity)
        {
            for (var y = top; y < top + h; y++)
            {
                for (var x = left; x < left + w; x++)
                {
                    var at = ((y * width) + x) * 4;
                    (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (color.Red, color.Green, color.Blue, opacity);
                }
            }
        }

        void Write(int[] digits, int left, int top, int size)
        {
            foreach (var (i, digit) in digits.Index())
            {
                foreach (var (at, _) in Digits[digit].Index().Where(d => d.Item == '1'))
                {
                    var (x, y) = (left + (((i * 4) + (at % 3)) * size), top + (at / 3 * size));
                    Fill(x, y, size, size, (255, 255, 255), pixels[(((y * width) + x) * 4) + 3]);
                }
            }
        }
    }

    /// <summary>As a film or a BMP has it without compression: blue first, the bottom row first, rows of whole four bytes.</summary>
    public static byte[] AsDib(Image image, int bitsPerPixel)
    {
        var bytes = bitsPerPixel / 8;
        var row = (int)AviFormat.RowSize(image.Width, bitsPerPixel);
        var result = new byte[row * image.Height];
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var from = image.Rgba.AsSpan(((y * image.Width) + x) * 4, 4);
                var to = result.AsSpan(((image.Height - 1 - y) * row) + (x * bytes), bytes);
                (to[0], to[1], to[2]) = (from[2], from[1], from[0]);
                if (bytes == 4)
                {
                    to[3] = from[3];
                }
            }
        }

        return result;
    }

    /// <summary>A BMP of 24 bits.</summary>
    public static byte[] Bmp(Image image)
    {
        var (format, pixels) = (AviVideo.Uncompressed(image.Width, image.Height, 24, 1, 1).Format, AsDib(image, 24));
        const int head = 14;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("BM"u8);
        w.Write(head + format.Length + pixels.Length);
        w.Write(0);
        w.Write(head + format.Length);
        w.Write(format.AsSpan());
        w.Write(pixels);
        return stream.ToArray();
    }
}
