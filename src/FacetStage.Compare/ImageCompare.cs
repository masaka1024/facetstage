using FacetStage.Formats;

namespace FacetStage.Compare;

/// <param name="MaskedMean">Mean absolute RGB difference (0-255) over the masked pixels; NaN if the mask is empty.</param>
/// <param name="WorstBlock">Largest window mean (16x16, stepped by 8 px) of the one-pixel tolerant difference, over the whole screen.</param>
/// <param name="WorstX">Left edge of that window, in pixels.</param>
/// <param name="WorstY">Top edge of that window, in pixels.</param>
/// <param name="MaskPixels">Number of masked pixels.</param>
public record CompareResult(double MaskedMean, double WorstBlock, int WorstX, int WorstY, int MaskPixels);

public static class ImageCompare
{
    private const int WindowSize = 16;
    private const int WindowStep = 8;
    private const int MaskThreshold = 8;
    private const int DiffImageGain = 4;

    public static CompareResult Compare(Image reference, Image actual, bool[] mask) =>
        CompareWithDifference(reference, actual, mask).Result;

    /// <summary>Like <see cref="Compare"/>, also returning the tolerant difference for <see cref="DiffImage"/>.</summary>
    internal static (CompareResult Result, int[] Difference) CompareWithDifference(Image reference, Image actual, bool[] mask)
    {
        RequireSameSize(reference, actual);
        if (mask.Length != reference.Width * reference.Height)
        {
            throw new ArgumentException("The mask size differs from the image size.", nameof(mask));
        }

        long sum = 0;
        var maskPixels = 0;
        for (var i = 0; i < mask.Length; i++)
        {
            if (mask[i])
            {
                sum += Distance(reference, i, actual, i);
                maskPixels++;
            }
        }

        var difference = TolerantDifference(reference, actual);
        var (worstBlock, worstX, worstY) = FindWorstWindow(difference, reference.Width, reference.Height);

        // NaN fails every "<= threshold" test, so an empty mask can never look like a match.
        var maskedMean = maskPixels == 0 ? double.NaN : sum / (3.0 * maskPixels);
        return (new CompareResult(maskedMean, worstBlock, worstX, worstY, maskPixels), difference);
    }

    /// <summary>Marks the pixels where some color channel differs by more than 8.</summary>
    public static bool[] MaskFromPair(Image withModel, Image withoutModel)
    {
        RequireSameSize(withModel, withoutModel);
        var a = withModel.Rgba;
        var b = withoutModel.Rgba;
        var mask = new bool[withModel.Width * withModel.Height];
        for (var i = 0; i < mask.Length; i++)
        {
            var p = i * 4;
            mask[i] = Math.Abs(a[p] - b[p]) > MaskThreshold
                || Math.Abs(a[p + 1] - b[p + 1]) > MaskThreshold
                || Math.Abs(a[p + 2] - b[p + 2]) > MaskThreshold;
        }

        return mask;
    }

    /// <summary>Gray picture of the tolerant difference, brightened 4 times.</summary>
    internal static Image DiffImage(int width, int height, int[] difference)
    {
        var rgba = new byte[difference.Length * 4];
        for (var i = 0; i < difference.Length; i++)
        {
            var gray = (byte)Math.Min(255, difference[i] * DiffImageGain / 3);
            rgba.AsSpan(i * 4, 3).Fill(gray);
            rgba[i * 4 + 3] = 255;
        }

        return new Image(width, height, rgba);
    }

    private static void RequireSameSize(Image a, Image b)
    {
        if (a.Width != b.Width || a.Height != b.Height)
        {
            throw new ArgumentException("The image sizes differ.");
        }
    }

    /// <summary>Sum of the absolute RGB differences (0-765) between pixel i of a and pixel j of b.</summary>
    private static int Distance(Image a, int i, Image b, int j)
    {
        var p = i * 4;
        var q = j * 4;
        return Math.Abs(a.Rgba[p] - b.Rgba[q])
            + Math.Abs(a.Rgba[p + 1] - b.Rgba[q + 1])
            + Math.Abs(a.Rgba[p + 2] - b.Rgba[q + 2]);
    }

    // max(min_q |A(p)-B(q)|, min_q |B(p)-A(q)|) with q in the 3x3 neighborhood of p. One-pixel shifts of an
    // outline cost nothing, while a line present in only one image is still found from that image's side.
    private static int[] TolerantDifference(Image a, Image b)
    {
        var width = a.Width;
        var height = a.Height;
        var difference = new int[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = y * width + x;
                var fromA = int.MaxValue;
                var fromB = int.MaxValue;
                for (var qy = Math.Max(0, y - 1); qy <= Math.Min(height - 1, y + 1); qy++)
                {
                    for (var qx = Math.Max(0, x - 1); qx <= Math.Min(width - 1, x + 1); qx++)
                    {
                        var q = qy * width + qx;
                        fromA = Math.Min(fromA, Distance(a, p, b, q));
                        fromB = Math.Min(fromB, Distance(b, p, a, q));
                    }
                }

                difference[p] = Math.Max(fromA, fromB);
            }
        }

        return difference;
    }

    // Windows overlap so that damage is measured the same wherever it falls. Those cut off by the right or
    // bottom edge average their own pixels only; a row or column of windows ends at the first one reaching the edge.
    private static (double Mean, int X, int Y) FindWorstWindow(int[] difference, int width, int height)
    {
        var integral = Integrate(difference, width, height);
        var stride = width + 1;
        var worst = (Mean: 0.0, X: 0, Y: 0);
        for (var top = 0; ; top += WindowStep)
        {
            var bottom = Math.Min(height, top + WindowSize);
            for (var left = 0; ; left += WindowStep)
            {
                var right = Math.Min(width, left + WindowSize);
                var sum = integral[bottom * stride + right] - integral[top * stride + right]
                    - integral[bottom * stride + left] + integral[top * stride + left];
                var mean = sum / (3.0 * (right - left) * (bottom - top));
                if (mean > worst.Mean)
                {
                    worst = (mean, left, top);
                }

                if (right == width)
                {
                    break;
                }
            }

            if (bottom == height)
            {
                return worst;
            }
        }
    }

    // Entry (x, y) of the (width + 1) x (height + 1) table is the sum of the values above and left of pixel (x, y).
    private static long[] Integrate(int[] values, int width, int height)
    {
        var stride = width + 1;
        var integral = new long[stride * (height + 1)];
        for (var y = 0; y < height; y++)
        {
            long row = 0;
            for (var x = 0; x < width; x++)
            {
                row += values[y * width + x];
                integral[(y + 1) * stride + x + 1] = integral[y * stride + x + 1] + row;
            }
        }

        return integral;
    }
}
