using FacetStage.Formats;

namespace FacetStage.Tests;

internal static class TestImages
{
    public static Image Solid(int width, int height, byte r, byte g, byte b)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (r, g, b, 255);
        }

        return new Image(width, height, rgba);
    }

    public static Image Fill(this Image image, int x, int y, int width, int height, byte r, byte g, byte b)
    {
        var rgba = (byte[])image.Rgba.Clone();
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++)
            {
                var i = (row * image.Width + column) * 4;
                (rgba[i], rgba[i + 1], rgba[i + 2]) = (r, g, b);
            }
        }

        return image with { Rgba = rgba };
    }

    public static bool[] FullMask(this Image image)
    {
        var mask = new bool[image.Width * image.Height];
        Array.Fill(mask, true);
        return mask;
    }
}
