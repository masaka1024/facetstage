using System.Buffers.Binary;

namespace FacetStage.Formats;

/// <summary>
/// Writes JPEG files as nearly every program reads them: baseline, with half as many colour values in each direction as brightness values (4:2:0), as MMD's have. The tables are those that the
/// standard proposes (ITU-T T.81, annex K). There is no opacity in them, so what is behind has to be in the colours already.
/// </summary>
public static class JpegWriter
{
    private const int UsualQuality = 95, Side = 8, BlockSize = 64, UnitSide = 16, LargestSide = 65535;

    /// <summary>From the lowest frequency to the highest.</summary>
    private static ReadOnlySpan<byte> ZigZag =>
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    /// <summary>For a quality of 50.</summary>
    private static ReadOnlySpan<byte> Brightness =>
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
    ];

    private static ReadOnlySpan<byte> Colour =>
    [
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
    ];

    private static readonly Codes BrightnessMean = new([0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0], [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]);
    private static readonly Codes ColourMean = new([0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0], [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]);

    private static readonly Codes BrightnessRest = new([0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7D],
        Convert.FromHexString("01020300041105122131410613516107227114328191A1082342B1C11552D1F02433627282090A161718191A25262728292A3435363738393A434445464748494A535455565758595A636465666768696A737475767778797A"
            + "838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AAB2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE1E2E3E4E5E6E7E8E9EAF1F2F3F4F5F6F7F8F9FA"));
    private static readonly Codes ColourRest = new([0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77],
        Convert.FromHexString("000102031104052131061241510761711322328108144291A1B1C109233352F0156272D10A162434E125F11718191A262728292A35363738393A434445464748494A535455565758595A636465666768696A737475767778797A"
            + "82838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AAB2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE2E3E4E5E6E7E8E9EAF2F3F4F5F6F7F8F9FA"));

    /// <summary>For each frequency the values of its wave at the eight places.</summary>
    private static readonly float[] Waves = [.. from u in Enumerable.Range(0, Side) from x in Enumerable.Range(0, Side)
        select (float)(Math.Cos(((2 * x) + 1) * u * Math.PI / (2 * Side)) * (u == 0 ? Math.Sqrt(0.125) : 0.5))];

    /// <param name="quality">From 1 to 100.</param>
    public static void Write(Stream stream, Image image, int quality = UsualQuality)
    {
        PngWriter.Check(image);
        ArgumentOutOfRangeException.ThrowIfLessThan(quality, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quality, 100);
        if (image.Width > LargestSide || image.Height > LargestSide)
        {
            throw new ArgumentException($"A JPEG has at most {LargestSide} pixels in each direction.", nameof(image));
        }

        byte[] brightness = Scaled(Brightness, quality), colour = Scaled(Colour, quality);
        WriteHead(stream, image, brightness, colour);

        var bits = new Bits(stream);
        var (y, cb, cr) = (new float[UnitSide * UnitSide], new float[BlockSize], new float[BlockSize]);
        var block = new float[BlockSize];
        int lastY = 0, lastCb = 0, lastCr = 0;
        for (var top = 0; top < image.Height; top += UnitSide)
        {
            for (var left = 0; left < image.Width; left += UnitSide)
            {
                Take(image, left, top, y, cb, cr);
                for (var i = 0; i < 4; i++)
                {
                    for (var row = 0; row < Side; row++)
                    {
                        y.AsSpan((((i >> 1) * Side) + row) * UnitSide + ((i & 1) * Side), Side).CopyTo(block.AsSpan(row * Side));
                    }

                    Encode(block, brightness, BrightnessMean, BrightnessRest, bits, ref lastY);
                }

                Encode(cb, colour, ColourMean, ColourRest, bits, ref lastCb);
                Encode(cr, colour, ColourMean, ColourRest, bits, ref lastCr);
            }
        }

        bits.End();
        stream.Write([0xFF, 0xD9]);
    }

    /// <summary>As the library of the Independent JPEG Group does it, so that a quality means what it means elsewhere.</summary>
    private static byte[] Scaled(ReadOnlySpan<byte> table, int quality)
    {
        var scale = quality < 50 ? 5000 / quality : 200 - (quality * 2);
        var result = new byte[BlockSize];
        for (var i = 0; i < BlockSize; i++)
        {
            result[i] = (byte)Math.Clamp(((table[i] * scale) + 50) / 100, 1, 255);
        }

        return result;
    }

    private static void WriteHead(Stream stream, Image image, byte[] brightness, byte[] colour)
    {
        // Version 1.1, square pixels, no small picture.
        stream.Write([0xFF, 0xD8]);
        Segment(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        Segment(0xDB, [0, .. InOrder(brightness)]);
        Segment(0xDB, [1, .. InOrder(colour)]);

        // 8 bits; brightness twice in each direction with the first table, the colours once with the second.
        Segment(0xC0, [8, (byte)(image.Height >> 8), (byte)image.Height, (byte)(image.Width >> 8), (byte)image.Width, 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1]);
        Segment(0xC4, [0x00, .. BrightnessMean.Written]);
        Segment(0xC4, [0x10, .. BrightnessRest.Written]);
        Segment(0xC4, [0x01, .. ColourMean.Written]);
        Segment(0xC4, [0x11, .. ColourRest.Written]);
        Segment(0xDA, [3, 1, 0x00, 2, 0x11, 3, 0x11, 0, BlockSize - 1, 0]);

        void Segment(byte kind, byte[] data)
        {
            Span<byte> head = [0xFF, kind, 0, 0];
            BinaryPrimitives.WriteUInt16BigEndian(head[2..], (ushort)(data.Length + 2));
            stream.Write(head);
            stream.Write(data);
        }

        static byte[] InOrder(byte[] table)
        {
            var result = new byte[BlockSize];
            for (var i = 0; i < BlockSize; i++)
            {
                result[i] = table[ZigZag[i]];
            }

            return result;
        }
    }

    /// <summary>16x16 pixels as brightness and colour around 0. Beyond the edges the last pixels go on.</summary>
    private static void Take(Image image, int left, int top, float[] y, float[] cb, float[] cr)
    {
        Array.Clear(cb);
        Array.Clear(cr);
        for (var row = 0; row < UnitSide; row++)
        {
            var line = Math.Min(top + row, image.Height - 1) * image.Width;
            for (var column = 0; column < UnitSide; column++)
            {
                var pixel = image.Rgba.AsSpan((line + Math.Min(left + column, image.Width - 1)) * 4, 3);
                float r = pixel[0], g = pixel[1], b = pixel[2];
                var small = ((row >> 1) * Side) + (column >> 1);
                y[(row * UnitSide) + column] = (0.299f * r) + (0.587f * g) + (0.114f * b) - 128;
                cb[small] += ((-0.168736f * r) - (0.331264f * g) + (0.5f * b)) / 4;
                cr[small] += ((0.5f * r) - (0.418688f * g) - (0.081312f * b)) / 4;
            }
        }
    }

    /// <param name="last">The mean of the block of this kind before, as only the difference is written.</param>
    private static void Encode(float[] block, byte[] table, Codes mean, Codes rest, Bits bits, ref int last)
    {
        Span<float> half = stackalloc float[BlockSize];
        Span<int> values = stackalloc int[BlockSize];
        for (var row = 0; row < Side; row++)
        {
            for (var u = 0; u < Side; u++)
            {
                var sum = 0f;
                for (var x = 0; x < Side; x++)
                {
                    sum += block[(row * Side) + x] * Waves[(u * Side) + x];
                }

                half[(row * Side) + u] = sum;
            }
        }

        for (var i = 0; i < BlockSize; i++)
        {
            var (at, sum) = (ZigZag[i], 0f);
            for (var row = 0; row < Side; row++)
            {
                sum += half[(row * Side) + (at % Side)] * Waves[(at / Side * Side) + row];
            }

            values[i] = (int)MathF.Round(sum / table[at]);
        }

        var difference = values[0] - last;
        last = values[0];
        Number(mean, 0, difference);
        var zeros = 0;
        for (var i = 1; i < BlockSize; i++)
        {
            if (values[i] == 0)
            {
                zeros++;
                continue;
            }

            for (; zeros > 15; zeros -= 16)
            {
                rest.Put(bits, 0xF0);
            }

            Number(rest, zeros, values[i]);
            zeros = 0;
        }

        if (zeros > 0)
        {
            rest.Put(bits, 0);
        }

        // How many bits it has, and then these; a negative one is written as one less.
        void Number(Codes codes, int zeros, int value)
        {
            var size = 32 - int.LeadingZeroCount(Math.Abs(value));
            codes.Put(bits, (zeros << 4) | size);
            bits.Put(value < 0 ? value - 1 : value, size);
        }
    }

    /// <summary>A Huffman table: the more often something comes, the shorter it is.</summary>
    private sealed class Codes
    {
        private readonly (int Code, int Size)[] _codes = new (int, int)[256];

        /// <param name="counts">How many codes there are of 1 bit, of 2 and so on.</param>
        /// <param name="values">What they mean, in the order of the codes.</param>
        public Codes(byte[] counts, byte[] values)
        {
            Written = [.. counts, .. values];
            var (code, next) = (0, 0);
            for (var size = 1; size <= counts.Length; size++, code <<= 1)
            {
                for (var i = 0; i < counts[size - 1]; i++)
                {
                    _codes[values[next++]] = (code++, size);
                }
            }
        }

        public byte[] Written { get; }

        public void Put(Bits bits, int value) => bits.Put(_codes[value].Code, _codes[value].Size);
    }

    private sealed class Bits(Stream stream)
    {
        private readonly byte[] _bytes = new byte[1 << 16];
        private int _count, _filled;
        private uint _waiting;

        /// <param name="value">Only its lowest bits count.</param>
        /// <param name="size">At most 16.</param>
        public void Put(int value, int size)
        {
            _waiting = (_waiting << size) | ((uint)value & ((1u << size) - 1));
            _filled += size;
            while (_filled >= 8)
            {
                _filled -= 8;
                var next = (byte)(_waiting >> _filled);
                Put(next);
                if (next == 0xFF)
                {
                    // Else it would be a mark.
                    Put(0);
                }
            }
        }

        /// <summary>The last byte is filled with ones.</summary>
        public void End()
        {
            Put(0x7F, 7);
            stream.Write(_bytes, 0, _count);
        }

        private void Put(byte value)
        {
            if (_count == _bytes.Length)
            {
                stream.Write(_bytes);
                _count = 0;
            }

            _bytes[_count++] = value;
        }
    }
}
