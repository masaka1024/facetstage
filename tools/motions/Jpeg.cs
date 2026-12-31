using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>Writes a small JPEG (baseline, all colours at full size, almost without loss), so that the parts of the recordings need no other program.</summary>
internal static class Jpeg
{
    private const int Size = 8;

    /// <summary>Everything is divided by this.</summary>
    private const int Step = 2;

    /// <summary>The order in which the 64 parts of a block stand in the file.</summary>
    private static readonly int[] Order = [.. Enumerable.Range(0, Size * Size).OrderBy(i => (i % Size) + (i / Size)).ThenBy(i => ((i % Size) + (i / Size)) % 2 == 0 ? i % Size : i / Size)];

    // Plain codes instead of good ones: the 12 sizes of a first part with 4 bits each, and all 162 pairs of zeros and size with 8.
    private static readonly byte[] First = [.. Enumerable.Range(0, 12).Select(i => (byte)i)];
    private static readonly byte[] Others = [0x00, 0xF0, .. from zeros in Enumerable.Range(0, 16) from bits in Enumerable.Range(1, 10) select (byte)((zeros << 4) | bits)];

    /// <summary>The opacity is left out.</summary>
    public static byte[] Write(Image image)
    {
        using var file = new MemoryStream();
        file.Write([0xFF, 0xD8]);
        Part(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        Part(0xDB, [0, .. Enumerable.Repeat((byte)Step, Size * Size)]);
        Part(0xC0, [8, .. Two(image.Height), .. Two(image.Width), 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0]);
        Part(0xC4, [0x00, .. Enumerable.Range(1, 16).Select(n => (byte)(n == 4 ? First.Length : 0)), .. First]);
        Part(0xC4, [0x10, .. Enumerable.Range(1, 16).Select(n => (byte)(n == 8 ? Others.Length : 0)), .. Others]);
        Part(0xDA, [3, 1, 0, 2, 0, 3, 0, 0, 63, 0]);

        var (held, count) = (0u, 0);
        var before = new int[3];
        for (var top = 0; top < image.Height; top += Size)
        {
            for (var left = 0; left < image.Width; left += Size)
            {
                for (var color = 0; color < 3; color++)
                {
                    Block(color, Transform(image, left, top, color));
                }
            }
        }

        while (count != 0)
        {
            Bits(1, 1);
        }

        file.Write([0xFF, 0xD9]);
        return file.ToArray();

        void Part(byte name, byte[] data)
        {
            file.Write([0xFF, name, .. Two(data.Length + 2)]);
            file.Write(data);
        }

        void Block(int color, int[] values)
        {
            Number(First, 4, 0, values[0] - before[color]);
            before[color] = values[0];
            var last = Array.FindLastIndex(values, v => v != 0);
            var zeros = 0;
            for (var i = 1; i <= last; i++)
            {
                if (values[i] == 0)
                {
                    zeros++;
                    continue;
                }

                for (; zeros > 15; zeros -= 16)
                {
                    Bits(Array.IndexOf(Others, (byte)0xF0), 8);
                }

                Number(Others, 8, zeros, values[i]);
                zeros = 0;
            }

            if (last < values.Length - 1)
            {
                Bits(Array.IndexOf(Others, (byte)0), 8);
            }
        }

        void Number(byte[] codes, int length, int zeros, int value)
        {
            var bits = 32 - BitOperations.LeadingZeroCount((uint)Math.Abs(value));
            Bits(Array.IndexOf(codes, (byte)((zeros << 4) | bits)), length);
            Bits(value < 0 ? value + (1 << bits) - 1 : value, bits);
        }

        void Bits(int value, int length)
        {
            for (var i = length - 1; i >= 0; i--)
            {
                held = (held << 1) | (uint)((value >> i) & 1);
                if (++count == 8)
                {
                    file.WriteByte((byte)held);
                    if ((byte)held == 0xFF)
                    {
                        file.WriteByte(0);
                    }

                    (held, count) = (0, 0);
                }
            }
        }
    }

    private static byte[] Two(int value) => [(byte)(value >> 8), (byte)value];

    /// <summary>One colour (light, blue, red) of a block as waves, divided and in the order of the file.</summary>
    private static int[] Transform(Image image, int left, int top, int color)
    {
        var values = new double[Size, Size];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var at = ((Math.Min(top + y, image.Height - 1) * image.Width) + Math.Min(left + x, image.Width - 1)) * 4;
                var (r, g, b) = (image.Rgba[at], image.Rgba[at + 1], image.Rgba[at + 2]);
                values[y, x] = color switch
                {
                    0 => (0.299 * r) + (0.587 * g) + (0.114 * b) - 128,
                    1 => (-0.168736 * r) - (0.331264 * g) + (0.5 * b),
                    _ => (0.5 * r) - (0.418688 * g) - (0.081312 * b),
                };
            }
        }

        return [.. Order.Select(i => Wave(i % Size, i / Size))];

        int Wave(int across, int down)
        {
            var sum = 0.0;
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    sum += values[y, x] * Math.Cos(((2 * x) + 1) * across * Math.PI / 16) * Math.Cos(((2 * y) + 1) * down * Math.PI / 16);
                }
            }

            return (int)Math.Round(sum / 4 * (across == 0 ? Math.Sqrt(0.5) : 1) * (down == 0 ? Math.Sqrt(0.5) : 1) / Step);
        }
    }
}
