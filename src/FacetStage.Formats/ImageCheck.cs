using System.Buffers.Binary;

namespace FacetStage.Formats;

/// <summary>
/// Looks through an image file before it is decoded. The decoder allocates from the size in the header and
/// quietly fills what a truncated file does not have, so both the size and the completeness are checked here,
/// without allocating anything for the picture.
/// </summary>
internal static class ImageCheck
{
    private const int MaxSide = 16384;

    /// <summary>16384x8192: room for any sky panorama, and at most 512 MB as 8-bit RGBA. For floats <see cref="PictureLimit"/> comes first.</summary>
    private const long MaxPixels = 16384L * 8192;

    public static bool IsHdr(ReadOnlySpan<byte> data) => data.StartsWith("#?"u8);

    /// <summary>Returns whether it is a png. Throws <see cref="FormatException"/> unless this is a complete bmp, jpg, png, tga or gif of an accepted size. (.hdr is checked by <see cref="HdrReader"/>.)</summary>
    public static bool Validate(ReadOnlySpan<byte> data)
    {
        var isPng = data.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        if (isPng) Png(data);
        else if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8])) Jpeg(data);
        else if (data.StartsWith("BM"u8)) Bmp(data);
        else if (data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8)) Gif(data);
        else Tga(data);
        return isPng;
    }

    private static FormatException Truncated() => new("ファイルが途中で切れています");

    private static FormatException Unknown() => new("対応していない形式か、壊れています");

    /// <param name="bytesPerPixel">As the picture is kept in memory.</param>
    public static void Size(long width, long height, int bytesPerPixel = 4)
    {
        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide || width * height > MaxPixels || !PictureLimit.Allows(width * bytesPerPixel, height))
        {
            throw new FormatException($"大きさ {width}x{height} は扱えません");
        }
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> data, ref long position, long count)
    {
        if (count < 0 || count > data.Length - position)
        {
            throw Truncated();
        }

        var span = data.Slice((int)position, (int)count);
        position += count;
        return span;
    }

    private static int U16(ReadOnlySpan<byte> data, ref long position) => BinaryPrimitives.ReadUInt16LittleEndian(Take(data, ref position, 2));

    private static void Png(ReadOnlySpan<byte> data)
    {
        long position = 8;
        for (var first = true; ; first = false)
        {
            var head = Take(data, ref position, 8);
            var length = BinaryPrimitives.ReadUInt32BigEndian(head);
            var type = head[4..];
            var body = Take(data, ref position, (long)length + 4); // and the CRC
            if (first)
            {
                if (!type.SequenceEqual("IHDR"u8) || length < 13)
                {
                    throw Unknown();
                }

                Size(BinaryPrimitives.ReadUInt32BigEndian(body), BinaryPrimitives.ReadUInt32BigEndian(body[4..]));
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                return;
            }
        }
    }

    /// <summary>Walks the segments up to the end-of-image marker.</summary>
    private static void Jpeg(ReadOnlySpan<byte> data)
    {
        var sized = false;
        var position = 2;
        while (position < data.Length)
        {
            if (data[position++] != 0xFF)
            {
                continue;
            }

            while (position < data.Length && data[position] == 0xFF)
            {
                position++;
            }

            if (position >= data.Length)
            {
                break;
            }

            var marker = data[position++];
            if (marker == 0xD9)
            {
                if (!sized)
                {
                    throw Unknown();
                }

                return;
            }

            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD8))
            {
                continue; // no length
            }

            long at = position;
            var length = BinaryPrimitives.ReadUInt16BigEndian(Take(data, ref at, 2));
            var body = Take(data, ref at, length - 2);
            position = (int)at;

            // Start of frame, except the table markers C4, C8 and CC.
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (body.Length < 5)
                {
                    throw Unknown();
                }

                Size(BinaryPrimitives.ReadUInt16BigEndian(body[3..]), BinaryPrimitives.ReadUInt16BigEndian(body[1..]));
                sized = true;
            }
            else if (marker == 0xDA)
            {
                // Coded data runs to the next marker; FF00 is a data byte and D0-D7 are restarts.
                while (position + 1 < data.Length
                    && !(data[position] == 0xFF && data[position + 1] is not (0x00 or 0xFF or (>= 0xD0 and <= 0xD7))))
                {
                    position++;
                }
            }
        }

        throw Truncated();
    }

    private static void Bmp(ReadOnlySpan<byte> data)
    {
        long position = 10;
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(Take(data, ref position, 4));
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(Take(data, ref position, 4));
        if (headerSize is not (12 or 40 or 56 or 108 or 124))
        {
            throw Unknown();
        }

        position = 14;
        var header = Take(data, ref position, headerSize);
        long width, height;
        int bits, compression = 0;
        if (headerSize == 12)
        {
            width = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
            height = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
            bits = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
        }
        else
        {
            width = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
            height = Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(header[8..])); // negative: top row first
            bits = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
            compression = BinaryPrimitives.ReadInt32LittleEndian(header[16..]);
        }

        if (compression is 1 or 2)
        {
            throw new FormatException("RLE圧縮のBMPには対応していません");
        }

        if (compression is not (0 or 3) || bits is not (1 or 4 or 8 or 16 or 24 or 32) || offset < 14 + headerSize)
        {
            throw Unknown();
        }

        Size(width, height);

        // Rows are padded to 4 bytes; some writers leave the last padding out.
        var stride = (width * bits + 31) / 32 * 4;
        if (offset + stride * (height - 1) + (width * bits + 7) / 8 > data.Length)
        {
            throw Truncated();
        }
    }

    /// <summary>Walks the blocks up to the end of the first frame, which is all that gets decoded.</summary>
    private static void Gif(ReadOnlySpan<byte> data)
    {
        long position = 6;
        var width = U16(data, ref position);
        var height = U16(data, ref position);
        Size(width, height);
        var flags = Take(data, ref position, 3)[0];
        if ((flags & 0x80) != 0)
        {
            Take(data, ref position, 3L << ((flags & 7) + 1));
        }

        while (true)
        {
            var block = Take(data, ref position, 1)[0];
            if (block == 0x21) // extension: a label, then sub-blocks
            {
                Take(data, ref position, 1);
                SubBlocks(data, ref position);
            }
            else if (block == 0x2C)
            {
                var local = Take(data, ref position, 9)[8];
                if ((local & 0x80) != 0)
                {
                    Take(data, ref position, 3L << ((local & 7) + 1));
                }

                Take(data, ref position, 1); // LZW code size
                SubBlocks(data, ref position);
                return;
            }
            else
            {
                throw Unknown(); // including a file without any frame
            }
        }
    }

    private static void SubBlocks(ReadOnlySpan<byte> data, ref long position)
    {
        int length;
        while ((length = Take(data, ref position, 1)[0]) != 0)
        {
            Take(data, ref position, length);
        }
    }

    /// <summary>TGA has no signature, so anything that is nothing else has to pass as one.</summary>
    private static void Tga(ReadOnlySpan<byte> data)
    {
        long position = 0;
        var header = Take(data, ref position, 18);
        var (idLength, mapType, type) = (header[0], header[1], header[2]);
        int first = BinaryPrimitives.ReadUInt16LittleEndian(header[3..]);
        int colours = BinaryPrimitives.ReadUInt16LittleEndian(header[5..]);
        var colourBits = header[7];
        int width = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        var bits = header[16];

        var indexed = type is 1 or 9;
        var valid = type is 1 or 2 or 3 or 9 or 10 or 11
            && mapType == (indexed ? 1 : 0)
            && (indexed
                ? bits is 8 or 16 && colours > 0 && colourBits is 8 or 15 or 16 or 24 or 32
                : bits is 8 or 15 or 16 or 24 or 32);
        if (!valid)
        {
            throw Unknown();
        }

        Size(width, height);
        Take(data, ref position, idLength);
        if (indexed)
        {
            // The decoder skips "first colour index" bytes before the palette.
            Take(data, ref position, first + (long)colours * ((colourBits + 7) / 8));
        }

        var bytesPerPixel = (bits + 7) / 8;
        var pixels = (long)width * height;
        if (type < 9)
        {
            Take(data, ref position, pixels * bytesPerPixel);
            return;
        }

        while (pixels > 0)
        {
            var packet = Take(data, ref position, 1)[0];
            var count = (packet & 127) + 1;
            Take(data, ref position, (packet & 128) != 0 ? bytesPerPixel : count * bytesPerPixel);
            pixels -= count;
        }
    }
}
