using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>Where a <see cref="GridPicture"/> lies in a picture of MMD, in pixels with fractions, also as far as it is outside. Turned over, a side is negative.</summary>
/// <param name="Left">Of the picture's own left edge.</param>
/// <param name="Number">Null when neither bar code is to be seen whole.</param>
internal sealed record GridPlace(double Left, double Top, double Width, double Height, int? Number);

/// <summary>Finds our own grid in a picture that MMD wrote, though it be scaled, moved, cut off, turned over or partly covered.</summary>
internal static class GridReader
{
    /// <summary>The fields differ by 24 at least; lossy pictures are off by a little.</summary>
    private const int Tolerance = 11;

    /// <summary>So many pixels between two fields may be mixed from both.</summary>
    private const int WidestEdge = 5;

    /// <summary>Fewer places than these that say the same are taken for an accident.</summary>
    private const int FewestEdges = 4;

    private static readonly (int R, int G, int B, int Column, int Row)[] Fields =
        [.. from row in Enumerable.Range(0, GridPicture.Rows) from column in Enumerable.Range(0, GridPicture.Columns) select Field(column, row)];

    /// <summary>Null when there is none, or too little of it: two edges between columns and two between rows must be there.</summary>
    /// <param name="part">Left, top, width and height of the part to look at, for a picture within the picture.</param>
    /// <param name="without">A part to leave out, for what is behind such a picture.</param>
    public static GridPlace? Find(Image image, (int Left, int Top, int Width, int Height)? part = null, (int Left, int Top, int Width, int Height)? without = null)
    {
        var (left, top, width, height) = part ?? (0, 0, image.Width, image.Height);
        var fields = new int[height, width];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                fields[y, x] = without is var (l, t, w, h) && left + x >= l && left + x < l + w && top + y >= t && top + y < t + h ? -1 : FieldOf(Pixel(left + x, top + y));
            }
        }

        var across = Line(height, width, (line, at) => fields[line, at], f => Fields[f].Column, f => Fields[f].Row);
        var down = Line(width, height, (line, at) => fields[at, line], f => Fields[f].Row, f => Fields[f].Column);
        if (across is not var (x0, stepX) || down is not var (y0, stepY))
        {
            return null;
        }

        var place = new GridPlace(left + x0, top + y0, stepX * GridPicture.Columns, stepY * GridPicture.Rows, null);
        return place with { Number = GridPicture.CodeRows.Select(NumberIn).FirstOrDefault(n => n is not null) };

        int? NumberIn(int row)
        {
            var y = place.Top + ((row + ((GridPicture.CodeTop + GridPicture.CodeBottom) / 2)) * stepY);
            var number = 0;
            for (var i = 0; i < GridPicture.CodeCells; i++)
            {
                var x = place.Left + ((GridPicture.CodeFirstColumn + ((i + 0.5) * GridPicture.CodeColumns / GridPicture.CodeCells)) * stepX);
                var (px, py) = ((int)Math.Floor(x), (int)Math.Floor(y));
                if (px < left || px >= left + width || py < top || py >= top + height)
                {
                    return null;
                }

                var color = Pixel(px, py);
                bool Is((byte R, byte G, byte B) other) => Math.Abs(color.R - other.R) < 60 && Math.Abs(color.G - other.G) < 60 && Math.Abs(color.B - other.B) < 60;
                if (i == 0 || i == GridPicture.CodeCells - 1)
                {
                    if (!Is(i == 0 ? GridPicture.Begin : GridPicture.End))
                    {
                        return null;
                    }
                }
                else if (Is((255, 255, 255)) || Is((0, 0, 0)))
                {
                    number = (number << 1) | (Is((255, 255, 255)) ? 1 : 0);
                }
                else
                {
                    return null;
                }
            }

            return number;
        }

        (int R, int G, int B) Pixel(int x, int y)
        {
            var at = ((y * image.Width) + x) * 4;
            return (image.Rgba[at], image.Rgba[at + 1], image.Rgba[at + 2]);
        }
    }

    /// <summary>Where the first field begins and how wide each is, from the edges between neighbours.</summary>
    private static (double Start, double Step)? Line(int lines, int length, Func<int, int, int> field, Func<int, int> along, Func<int, int> beside)
    {
        var edges = new Dictionary<int, List<double>>();
        for (var line = 0; line < lines; line++)
        {
            var (last, lastAt) = (-1, 0);
            for (var at = 0; at < length; at++)
            {
                var now = field(line, at);
                if (now < 0)
                {
                    continue;
                }

                if (last >= 0 && at - lastAt <= WidestEdge + 1 && beside(now) == beside(last) && Math.Abs(along(now) - along(last)) == 1)
                {
                    var edge = Math.Max(along(now), along(last));
                    if (!edges.TryGetValue(edge, out var all))
                    {
                        edges[edge] = all = [];
                    }

                    all.Add((at + lastAt + 1) / 2.0);
                }

                (last, lastAt) = (now, at);
            }
        }

        var points = edges.Where(e => e.Value.Count >= FewestEdges).Select(e => (Edge: (double)e.Key, At: e.Value.Order().ElementAt(e.Value.Count / 2))).ToList();
        if (points.Count < 2)
        {
            return null;
        }

        var (middle, center) = (points.Average(p => p.Edge), points.Average(p => p.At));
        var step = points.Sum(p => (p.Edge - middle) * (p.At - center)) / points.Sum(p => (p.Edge - middle) * (p.Edge - middle));
        return (center - (step * middle), step);
    }

    private static int FieldOf((int R, int G, int B) color) => Array.FindIndex(Fields, f => Math.Max(Math.Abs(f.R - color.R), Math.Max(Math.Abs(f.G - color.G), Math.Abs(f.B - color.B))) <= Tolerance);

    private static (int, int, int, int, int) Field(int column, int row)
    {
        var isCorner = (row is 0 or GridPicture.Rows - 1) && (column is 0 or GridPicture.Columns - 1);
        var (r, g, b) = isCorner ? GridPicture.Corners[(row == 0 ? 0 : 2) + (column == 0 ? 0 : 1)] : GridPicture.ColorOf(column, row);
        return (r, g, b, column, row);
    }
}

/// <summary>Reads the numbers that timecode.fxsub writes into the picture.</summary>
internal static class TimeReader
{
    private const int Fields = 24;

    /// <summary>What a bar says that is full: this much or more, as timecode.fxsub stops there. Without SyncInEditMode the time of an edited picture may well be more.</summary>
    public const double MostTime = 209.7151, MostElapsed = 20.97151;

    /// <summary>TIME and ELAPSEDTIME in seconds: without anything, and with SyncInEditMode. Null for one that is not to be read.</summary>
    public static (double? Time, double? Elapsed, double? TimeSync, double? ElapsedSync) Read(Image image) =>
        (At(-0.5, 0.94, image) / 10000.0, At(0.5, 0.94, image) / 100000.0, At(-0.5, 0.84, image) / 10000.0, At(0.5, 0.84, image) / 100000.0);

    private static int? At(double x, double y, Image image)
    {
        var row = (int)((1 - y) / 2 * image.Height);
        var number = 0;
        var sign = 1;
        for (var i = 0; i < Fields; i++)
        {
            var column = (int)((x - 0.45 + ((i + 0.5) * 0.9 / Fields) + 1) / 2 * image.Width);
            var color = image.Rgba.AsSpan(((row * image.Width) + column) * 4, 3);
            var (r, g, b) = (color[0] > 127, color[1] > 127, color[2] > 127);
            if (i == 0 ? (r, g, b) != (true, false, true) : i == Fields - 1 ? (r, g, b) != (false, true, false) : r != g || g != b)
            {
                return null;
            }

            if (i == 1)
            {
                sign = r ? -1 : 1;
            }
            else if (i is > 1 and < Fields - 1)
            {
                number = (number << 1) | (r ? 1 : 0);
            }
        }

        return sign * number;
    }
}
