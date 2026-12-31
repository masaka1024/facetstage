using System.Buffers.Binary;
using System.Text;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>Writes small picture files of every kind the loader reads.</summary>
internal static class TestImageFiles
{
    public static readonly Dictionary<string, Func<int, int, byte[]>> All = new()
    {
        ["bmp"] = Bmp,
        ["tga"] = (w, h) => Tga(w, h, 2, [.. Enumerable.Repeat((byte)7, w * h * 3)]),
        ["tga-rle"] = (w, h) => Tga(w, h, 10, [.. Enumerable.Range(0, w * h).SelectMany(_ => new byte[] { 0x80, 1, 2, 3 })]),
        ["tga-palette"] = (w, h) => Tga(w, h, 1, [1, 2, 3, 4, 5, 6, .. new byte[w * h]], colours: 2),
        ["hdr"] = HdrRle,
        ["hdr-flat"] = (w, h) => [.. HdrHeader(w, h), .. Enumerable.Repeat((byte)128, w * h * 4)],
        ["png"] = Png,
        ["jpg"] = Jpg,
        ["gif"] = Gif,
    };

    /// <summary>Writes another size into the header of a file made by <see cref="All"/>.</summary>
    public static byte[] Resize(string kind, byte[] bytes, int width, int height)
    {
        switch (kind)
        {
            case "bmp":
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), width);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), height);
                break;
            case "png":
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
                break;
            case "gif":
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), (ushort)width);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)height);
                break;
            case "jpg":
                var frame = bytes.AsSpan().IndexOf([(byte)0xFF, (byte)0xC0]);
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(frame + 5), (ushort)height);
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(frame + 7), (ushort)width);
                break;
            case "hdr" or "hdr-flat":
                var old = HdrHeader(16, 9);
                return [.. HdrHeader(width, height), .. bytes[old.Length..]];
            default: // tga
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), (ushort)width);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), (ushort)height);
                break;
        }

        return bytes;
    }

    private static byte[] Bmp(int width, int height)
    {
        var stride = (width * 3 + 3) / 4 * 4;
        var bytes = new byte[54 + stride * height];
        "BM"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), height);
        bytes[26] = 1;
        bytes[28] = 24;
        return bytes;
    }

    private static byte[] Tga(int width, int height, byte type, byte[] data, int colours = 0)
    {
        var header = new byte[18];
        header[1] = (byte)(colours > 0 ? 1 : 0);
        header[2] = type;
        header[5] = (byte)colours;
        header[7] = (byte)(colours > 0 ? 24 : 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), (ushort)height);
        header[16] = (byte)(colours > 0 ? 8 : 24);
        return [.. header, .. data];
    }

    private static byte[] HdrHeader(int width, int height) =>
        Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {height} +X {width}\n");

    /// <summary>Each scanline: the marker, then four components written as runs.</summary>
    private static byte[] HdrRle(int width, int height)
    {
        var bytes = new List<byte>(HdrHeader(width, height));
        for (var y = 0; y < height; y++)
        {
            bytes.AddRange([2, 2, (byte)(width >> 8), (byte)width]);
            for (var component = 0; component < 4; component++)
            {
                for (var left = width; left > 0; left -= 127)
                {
                    bytes.AddRange([(byte)(128 + Math.Min(left, 127)), 128]);
                }
            }
        }

        return [.. bytes];
    }

    /// <summary>A complete .hdr in 12 bytes a row, so that also the largest pictures are small files: every row is one colour, repeated.</summary>
    public static byte[] HdrOfOneColour(int width, int height)
    {
        var rest = width - 1;
        byte[] row = [128, 128, 128, 128, 1, 1, 1, (byte)rest, 1, 1, 1, (byte)(rest >> 8)];
        return [.. HdrHeader(width, height), .. Enumerable.Repeat(row, height).SelectMany(bytes => bytes)];
    }

    private static byte[] Png(int width, int height)
    {
        var path = Path.GetTempFileName();
        try
        {
            PngWriter.Save(path, TestImages.Solid(width, height, 1, 2, 3));
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A grey baseline JPEG: one quantisation table, one-code Huffman tables, every block zero.</summary>
    private static byte[] Jpg(int width, int height)
    {
        var blocks = (width + 7) / 8 * ((height + 7) / 8);
        byte[] huffman = [1, .. new byte[15], 0]; // one code of one bit for the value 0
        byte[] bytes =
        [
            0xFF, 0xD8,
            0xFF, 0xDB, 0, 67, 0, .. Enumerable.Repeat((byte)1, 64),
            0xFF, 0xC0, 0, 11, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0,
            0xFF, 0xC4, 0, 20, 0x00, .. huffman,
            0xFF, 0xC4, 0, 20, 0x10, .. huffman,
            0xFF, 0xDA, 0, 8, 1, 1, 0x00, 0, 63, 0,
            .. new byte[(blocks * 2 + 7) / 8], // two zero bits per block
            0xFF, 0xD9,
        ];
        return bytes;
    }

    /// <summary>One frame; the codes are "clear, pixel 0" repeated, then "end".</summary>
    private static byte[] Gif(int width, int height)
    {
        var codes = new List<int>();
        for (var i = 0; i < width * height; i++)
        {
            codes.AddRange([4, 0]);
        }

        codes.Add(5);
        var data = new byte[(codes.Count * 3 + 7) / 8];
        for (var i = 0; i < codes.Count; i++)
        {
            for (var bit = 0; bit < 3; bit++)
            {
                data[(i * 3 + bit) / 8] |= (byte)(((codes[i] >> bit) & 1) << ((i * 3 + bit) % 8));
            }
        }

        var bytes = new List<byte>([.. "GIF89a"u8, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8), 0x80, 0, 0, 255, 0, 0, 0, 0, 255]);
        bytes.AddRange([0x2C, 0, 0, 0, 0, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8), 0, 2]);
        foreach (var chunk in data.Chunk(255))
        {
            bytes.Add((byte)chunk.Length);
            bytes.AddRange(chunk);
        }

        bytes.AddRange([0, 0x3B]);
        return [.. bytes];
    }
}
