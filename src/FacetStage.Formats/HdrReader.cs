using System.Globalization;
using System.Text;

namespace FacetStage.Formats;

/// <summary>
/// Reads a Radiance .hdr the way D3DX9_43 does, which is what MikuMikuEffect's textures hold. Each colour is
/// (mantissa + 0.5) * 2^(exponent - 136), also for exponent 0, so black is a tiny number above zero; EXPOSURE
/// lines divide. Behaviour measured against D3DXCreateTextureFromFileExW.
/// </summary>
internal static class HdrReader
{
    public static FloatImage Read(ReadOnlySpan<byte> data)
    {
        var position = 0;
        var exposure = ReadHeader(data, ref position, out var width, out var height);
        ImageCheck.Size(width, height, 4 * sizeof(float));

        // The first pass only checks that all scanlines are there, so a small file cannot ask for a large picture.
        var start = position;
        Scanlines(data, position, width, height, null);
        var pixels = new float[4 * width * height];
        Scanlines(data, start, width, height, pixels);

        var scale = 1f / exposure;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var step = MathF.ScaleB(1, (int)pixels[i + 3] - 136);
            for (var k = 0; k < 3; k++)
            {
                pixels[i + k] = (pixels[i + k] + 0.5f) * step * scale;
            }

            pixels[i + 3] = 1;
        }

        return new FloatImage(width, height, pixels);
    }

    private static FormatException Truncated() => new("ファイルが途中で切れています");

    private static FormatException Unknown() => new("対応していない形式か、壊れています");

    /// <summary>Returns the product of the EXPOSURE lines.</summary>
    private static float ReadHeader(ReadOnlySpan<byte> data, ref int position, out int width, out int height)
    {
        if (!Line(data, ref position).StartsWith("#?RADIANCE", StringComparison.Ordinal))
        {
            throw Unknown();
        }

        var exposure = 1f;
        var hasFormat = false;
        for (var line = Line(data, ref position); line.Length > 0; line = Line(data, ref position))
        {
            if (line.StartsWith("FORMAT=", StringComparison.Ordinal))
            {
                // D3DX9 does not convert XYZ colours; it takes the numbers as they are. One bad line of several is enough to refuse the file.
                hasFormat = line is "FORMAT=32-bit_rle_rgbe" or "FORMAT=32-bit_rle_xyze" ? true : throw Unknown();
            }
            else if (line.StartsWith("EXPOSURE=", StringComparison.Ordinal))
            {
                var text = line.AsSpan("EXPOSURE=".Length).Trim(" \t\r");
                if (text.ContainsAnyExcept("0123456789+-.eE")
                    || !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    throw Unknown();
                }

                exposure *= value;
            }
        }

        if (!hasFormat)
        {
            throw Unknown();
        }

        // Only the usual orientation: top to bottom, left to right.
        var parts = Line(data, ref position).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4 || parts[0] != "-Y" || parts[2] != "+X")
        {
            throw Unknown();
        }

        var digits = parts[3].AsSpan().IndexOfAnyExceptInRange('0', '9');
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out height)
            || !int.TryParse(parts[3].AsSpan(0, digits < 0 ? parts[3].Length : digits), NumberStyles.None, CultureInfo.InvariantCulture, out width))
        {
            throw Unknown();
        }

        return exposure;
    }

    private static string Line(ReadOnlySpan<byte> data, ref int position)
    {
        var rest = data[position..];
        var end = rest.IndexOf((byte)'\n');
        if (end < 0)
        {
            throw Truncated();
        }

        position += end + 1;
        return Encoding.ASCII.GetString(rest[..end]);
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> data, scoped ref int position, int count)
    {
        if (count > data.Length - position)
        {
            throw Truncated();
        }

        position += count;
        return data.Slice(position - count, count);
    }

    /// <summary>Walks the scanlines. With <paramref name="pixels"/>, stores the four bytes of each texel in it.</summary>
    private static void Scanlines(ReadOnlySpan<byte> data, int position, int width, int height, float[]? pixels)
    {
        for (var row = 0; row < height; row++)
        {
            var first = 4 * width * row;
            var marker = Take(data, ref position, 4);
            // One 2 is enough for D3DX9 to take these bytes for a run-length marker.
            if (marker[0] == 2 || marker[1] == 2)
            {
                if (((marker[2] << 8) | marker[3]) != width)
                {
                    throw Unknown();
                }

                RunLength(data, ref position, width, pixels, first);
            }
            else
            {
                Plain(data, ref position, width, marker, pixels, first);
            }
        }
    }

    /// <summary>The four components one after the other, each as runs (count above 128) and literals.</summary>
    private static void RunLength(ReadOnlySpan<byte> data, ref int position, int width, float[]? pixels, int first)
    {
        for (var component = 0; component < 4; component++)
        {
            for (var x = 0; x < width;)
            {
                var count = (int)Take(data, ref position, 1)[0];
                var run = count > 128;
                count = run ? count - 128 : count;
                if (count > width - x)
                {
                    throw Unknown();
                }

                var values = Take(data, ref position, run ? 1 : count);
                if (pixels is not null)
                {
                    for (var i = 0; i < count; i++)
                    {
                        pixels[first + 4 * (x + i) + component] = values[run ? 0 : i];
                    }
                }

                x += count;
            }
        }
    }

    /// <summary>
    /// Plain pixels, where (1,1,1,n) repeats the previous one n times (the old run-length code). D3DX9 took the
    /// first four bytes to look for the marker and does not go back: they are only "the previous pixel", the line
    /// holds width - 1 pixels after them and the last texel stays unfilled (here four zero bytes).
    /// </summary>
    private static void Plain(ReadOnlySpan<byte> data, ref int position, int width, ReadOnlySpan<byte> previous, float[]? pixels, int first)
    {
        var shift = 0;
        for (var x = 0; x < width - 1;)
        {
            var texel = Take(data, ref position, 4);
            long count = 1;
            if (texel[0] == 1 && texel[1] == 1 && texel[2] == 1)
            {
                // Markers that follow each other are the higher bytes of one count.
                count = (long)texel[3] << shift;
                shift = Math.Min(shift + 8, 32);
                if (count > width - 1 - x)
                {
                    throw Unknown();
                }
            }
            else
            {
                previous = texel;
                shift = 0;
            }

            if (pixels is not null)
            {
                for (var i = 0; i < count; i++)
                {
                    for (var k = 0; k < 4; k++)
                    {
                        pixels[first + 4 * (x + i) + k] = previous[k];
                    }
                }
            }

            x += (int)count;
        }
    }
}
