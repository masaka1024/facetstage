using System.Numerics;

namespace FacetStage.Formats;

/// <summary>What D3DX does with a picture when it makes a texture of it, compared with the results of D3DX itself.</summary>
public static class D3dxImage
{
    /// <summary>
    /// Stretches a picture to the next powers of two, as in MMD and MME (recorded: 100x100 became 128x128); one that has such a
    /// size stays as it is. A new pixel is the mean, over its area, of a picture that goes straight from the middle of one old
    /// pixel to that of the next, and past the last one on to the first. Every value is within 1 of 255 of D3DX, which also
    /// dithers; that is left out.
    /// </summary>
    public static Image Stretch(Image image) => Stretch(image, (int)BitOperations.RoundUpToPowerOf2((uint)image.Width), (int)BitOperations.RoundUpToPowerOf2((uint)image.Height));

    /// <summary>The same to any size that is not smaller.</summary>
    public static Image Stretch(Image image, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, image.Width);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, image.Height);
        if ((width, height) == (image.Width, image.Height))
        {
            return image;
        }

        var (columns, rows) = (Shares(image.Width, width), Shares(image.Height, height));
        var rgba = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                WritePixel(image, columns[x], rows[y], rgba.AsSpan(((y * width) + x) * 4, 4));
            }
        });
        return new Image(width, height, rgba);
    }

    /// <summary>One pixel of what <see cref="Stretch"/> gives, as red, green, blue, alpha, without making the whole picture.</summary>
    public static byte[] StretchedPixel(Image image, int x, int y)
    {
        var (width, height) = ((int)BitOperations.RoundUpToPowerOf2((uint)image.Width), (int)BitOperations.RoundUpToPowerOf2((uint)image.Height));
        if ((width, height) == (image.Width, image.Height))
        {
            return image.Rgba.AsSpan(((y * width) + x) * 4, 4).ToArray();
        }

        var pixel = new byte[4];
        WritePixel(image, Share(image.Width, width, x), Share(image.Height, height, y), pixel);
        return pixel;
    }

    private static void WritePixel(Image image, (int Place, float Share)[] columns, (int Place, float Share)[] rows, Span<byte> pixel)
    {
        var sum = Vector4.Zero;
        foreach (var (row, down) in rows)
        {
            foreach (var (column, across) in columns)
            {
                var at = ((row * image.Width) + column) * 4;
                sum += new Vector4(image.Rgba[at], image.Rgba[at + 1], image.Rgba[at + 2], image.Rgba[at + 3]) * (down * across);
            }
        }

        for (var i = 0; i < 4; i++)
        {
            pixel[i] = (byte)Math.Clamp(sum[i] + 0.5f, 0, 255);
        }
    }

    /// <summary>
    /// The picture and all smaller levels, each the mean of four pixels. Exactly those of D3DX: it rounds halves up, a graphics
    /// card to the even number, and in a normal map the difference tilts everything a little.
    /// </summary>
    /// <param name="image">With powers of two as its size.</param>
    public static IEnumerable<Image> Levels(Image image)
    {
        yield return image;
        while (image.Width > 1 || image.Height > 1)
        {
            var (from, width, height) = (image, Math.Max(image.Width / 2, 1), Math.Max(image.Height / 2, 1));
            var rgba = new byte[width * height * 4];
            Parallel.For(0, height, y =>
            {
                for (var i = 0; i < width * 4; i++)
                {
                    var x = i / 4;
                    var column = ((from.Width == 1 ? x : x * 2) * 4) + (i % 4);
                    var row = (from.Height == 1 ? y : y * 2) * from.Width * 4;
                    var nextColumn = column + (from.Width == 1 ? 0 : 4);
                    var nextRow = row + (from.Height == 1 ? 0 : from.Width * 4);
                    var sum = from.Rgba[row + column] + from.Rgba[row + nextColumn] + from.Rgba[nextRow + column] + from.Rgba[nextRow + nextColumn];
                    rgba[(y * width * 4) + i] = (byte)((sum + 2) / 4);
                }
            });
            yield return image = new Image(width, height, rgba);
        }
    }

    /// <summary>For each new pixel the old ones it is made of, with how much of each.</summary>
    private static (int Place, float Share)[][] Shares(int from, int to) => [.. Enumerable.Range(0, to).Select(i => Share(from, to, i))];

    private static (int Place, float Share)[] Share(int from, int to, int i)
    {
        var size = (double)from / to;
        return [.. Enumerable.Range((int)Math.Floor((i * size) - 0.5), 4)
            .Select(k => (Place: (k + from) % from, Share: (float)((Below(((i + 1) * size) - k - 0.5) - Below((i * size) - k - 0.5)) / size)))
            .Where(share => share.Share > 0)];

        // How much of a tent of width 2 around 0 lies below a place.
        static double Below(double place) => place switch
        {
            <= -1 => 0,
            <= 0 => (place + 1) * (place + 1) / 2,
            < 1 => 1 - ((1 - place) * (1 - place) / 2),
            _ => 1,
        };
    }
}
