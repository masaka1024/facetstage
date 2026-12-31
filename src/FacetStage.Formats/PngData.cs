using System.Buffers.Binary;
using System.IO.Compression;

namespace FacetStage.Formats;

/// <summary>
/// The packed pixels of a PNG. The decoder unpacks all there is and only then looks how much it needs, so a file of a megabyte
/// could take gigabytes. So it never sees the file, only a new one with the pixels unpacked here as far as the header says:
/// whatever else a stranger's file holds cannot make the two disagree.
/// </summary>
internal static class PngData
{
    /// <summary>One byte of deflate never becomes more than this.</summary>
    private const int MostPerByte = 1032;

    /// <summary>Up to here the new file is not packed. Packing takes time, but larger ones would need too much memory.</summary>
    private const int LargestUnpacked = 300_000_000;

    /// <summary>Corner and steps of the pixels in each of the seven parts of an interlaced picture.</summary>
    private static readonly (int X, int Y, int StepX, int StepY)[] Passes =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    /// <summary>How many bytes the pixels take unpacked, each row with one more in front.</summary>
    /// <param name="header">The contents of IHDR, whose size has been checked.</param>
    /// <exception cref="FormatException">There is no such kind of PNG.</exception>
    private static long Size(ReadOnlySpan<byte> header)
    {
        var (width, height) = (BinaryPrimitives.ReadInt32BigEndian(header), BinaryPrimitives.ReadInt32BigEndian(header[4..]));
        var (depth, color, interlace) = (header[8], header[9], header[12]);
        long bits = (color, depth) switch
        {
            (0, 1 or 2 or 4 or 8 or 16) or (3, 1 or 2 or 4 or 8) => depth,
            (2, 8 or 16) => depth * 3,
            (4, 8 or 16) => depth * 2,
            (6, 8 or 16) => depth * 4,
            _ => throw new FormatException("対応していない形式か、壊れています"),
        };
        long Rows(long columns, long rows) => columns == 0 ? 0 : rows * (1 + (((columns * bits) + 7) / 8));
        return interlace == 0
            ? Rows(width, height)
            : Passes.Sum(pass => Rows((width - pass.X + pass.StepX - 1) / pass.StepX, (height - pass.Y + pass.StepY - 1) / pass.StepY));
    }

    /// <summary>
    /// The picture as a file for the decoder: header, palette, transparent colour and exactly the pixels that belong to it. There
    /// may be zeros behind its end.
    /// </summary>
    /// <param name="file">A PNG that <see cref="ImageCheck"/> has looked through.</param>
    /// <exception cref="FormatException">Pixels are missing, or it has parts that change the meaning of the others.</exception>
    public static byte[] Rebuild(byte[] file)
    {
        var size = Size(file.AsSpan(16));
        long packed = 0;
        foreach (var (start, length) in Chunks(file))
        {
            // A capital says that nobody who does not know the chunk can read the picture. CgBI of Apple is one: another
            // order of colours and other packing.
            var type = Type(file, start);
            if (char.IsAsciiLetterUpper((char)type[0]) && !IsKnown(type) && !type.SequenceEqual("IEND"u8))
            {
                throw new FormatException($"「{System.Text.Encoding.ASCII.GetString(type)}」という部分のあるPNGには対応していません");
            }

            packed += type.SequenceEqual("IDAT"u8) ? length : 0;
        }

        if (size > (packed + 1) * MostPerByte)
        {
            throw new FormatException("画像のデータが足りません");
        }

        var level = size <= LargestUnpacked ? CompressionLevel.NoCompression : CompressionLevel.Fastest;
        var result = new MemoryStream(level == CompressionLevel.NoCompression ? (int)(size + (size / 1000)) + 4096 : 0);
        var isDone = false;
        result.Write(file.AsSpan(0, 8));
        foreach (var (start, length) in Chunks(file))
        {
            var type = Type(file, start);
            if (!type.SequenceEqual("IDAT"u8))
            {
                if (IsKnown(type) || type.SequenceEqual("IEND"u8))
                {
                    result.Write(file.AsSpan(start - 8, length + 12));
                }
            }
            else if (!isDone)
            {
                WritePixels(result, file, size, level);
                isDone = true;
            }
        }

        return result.GetBuffer();
    }

    private static ReadOnlySpan<byte> Type(byte[] file, int start) => file.AsSpan(start - 4, 4);

    private static bool IsKnown(ReadOnlySpan<byte> type) =>
        type.SequenceEqual("IHDR"u8) || type.SequenceEqual("PLTE"u8) || type.SequenceEqual("tRNS"u8) || type.SequenceEqual("IDAT"u8);

    private static void WritePixels(MemoryStream result, byte[] file, long size, CompressionLevel level)
    {
        Span<byte> number = stackalloc byte[4];
        var start = result.Position;
        result.Write(number);
        result.Write("IDAT"u8);

        // Without the two bytes in front, and without the sum at the end, which the decoder does not check either.
        var chunks = new PixelStream(file);
        chunks.ReadAtLeast(new byte[2], 2, false);
        using (var pixels = new DeflateStream(chunks, CompressionMode.Decompress))
        using (var zlib = new ZLibStream(result, level, true))
        {
            var buffer = new byte[81920];
            for (var left = size; left > 0;)
            {
                var read = pixels.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                if (read == 0)
                {
                    throw new FormatException("画像のデータが足りません");
                }

                zlib.Write(buffer, 0, read);
                left -= read;
            }
        }

        BinaryPrimitives.WriteInt32BigEndian(number, (int)(result.Position - start - 8));
        result.Position = start;
        result.Write(number);
        result.Position = result.Length;
        result.Write(stackalloc byte[4]); // the decoder does not check this sum
    }

    /// <summary>Start and length of the contents of every chunk up to IEND.</summary>
    private static IEnumerable<(int Start, int Length)> Chunks(byte[] file)
    {
        var at = 8;
        bool isEnd;
        do
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            var type = file.AsSpan(at + 4, 4);
            isEnd = type.SequenceEqual("IEND"u8);
            yield return (at + 8, length);
            at += length + 12;
        }
        while (!isEnd);
    }

    /// <summary>The contents of all IDAT chunks as one.</summary>
    private sealed class PixelStream(byte[] file) : Stream
    {
        private readonly IEnumerator<(int Start, int Length)> _chunks = Chunks(file).GetEnumerator();
        private int _position;
        private int _left;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(Span<byte> buffer)
        {
            while (_left == 0)
            {
                if (!_chunks.MoveNext())
                {
                    return 0;
                }

                (_position, _left) = (_chunks.Current.Start, Type(file, _chunks.Current.Start).SequenceEqual("IDAT"u8) ? _chunks.Current.Length : 0);
            }

            var count = Math.Min(buffer.Length, _left);
            file.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            _left -= count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
