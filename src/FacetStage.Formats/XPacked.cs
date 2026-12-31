using System.Buffers.Binary;
using System.IO.Compression;

namespace FacetStage.Formats;

/// <summary>
/// The compressed form of .x (MSZIP): behind the header the size of the whole file, then blocks of up to 32 KB. Each is a
/// deflate stream of its own that may refer to the 32 KB before it.
/// </summary>
internal static class XPacked
{
    private const int HeaderSize = 16;
    private const int BlockHeader = 4;
    private const int MaxBlockSize = 32768;
    private const int MaxSize = 256 * 1024 * 1024;

    /// <summary>Twice as many as the largest file needs. Unpacking a block costs time, however little is in it.</summary>
    private const int MaxBlocks = 2 * (MaxSize / MaxBlockSize);

    /// <summary>The file as if it had not been compressed, with the header it came with.</summary>
    /// <param name="hasDeclaredSize">Whether the size is what the file says. Nothing depends on it.</param>
    public static byte[] Unpack(byte[] file, out bool hasDeclaredSize)
    {
        if (file.Length < HeaderSize + 4)
        {
            throw XTokens.Error("圧縮されたデータがありません");
        }

        var blocks = Blocks(file);
        var result = new byte[HeaderSize + blocks.Sum(block => block.Size)];
        file.AsSpan(0, HeaderSize).CopyTo(result);
        var done = HeaderSize;
        var input = new byte[5 + MaxBlockSize + ushort.MaxValue];
        foreach (var (start, length, size) in blocks)
        {
            Unpack(file.AsSpan(start, length), result.AsSpan(HeaderSize, done + size - HeaderSize), done - HeaderSize, input);
            done += size;
        }

        hasDeclaredSize = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(HeaderSize)) == (uint)result.Length;
        return result;
    }

    /// <summary>Where the packed bytes of every block are and how many they become. Nothing is unpacked before all of it fits.</summary>
    private static List<(int Start, int Length, int Size)> Blocks(byte[] file)
    {
        var blocks = new List<(int Start, int Length, int Size)>();
        long total = HeaderSize;
        var at = HeaderSize + 4;
        while (file.Length - at >= BlockHeader)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at));
            int length = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 2));
            at += BlockHeader;
            if (size is 0 or > MaxBlockSize || length < 2 || length > file.Length - at || !file.AsSpan(at, 2).SequenceEqual("CK"u8))
            {
                throw Damaged();
            }

            total += size;
            if (total > MaxSize)
            {
                throw XTokens.Error("圧縮を解くと 256 MB を超えるため、読みません");
            }

            if (blocks.Count == MaxBlocks)
            {
                throw XTokens.Error("圧縮されたデータが細かく分かれすぎています");
            }

            blocks.Add((at + 2, length - 2, size));
            at += length;
        }

        return blocks;
    }

    /// <param name="output">All that has been unpacked, and room for this block at the end.</param>
    /// <param name="input">Room for what the decoder reads.</param>
    private static void Unpack(ReadOnlySpan<byte> packed, Span<byte> output, int done, byte[] input)
    {
        // .NET has no way to give it the bytes before, so they come first as a block that is not packed.
        var history = output[Math.Max(done - MaxBlockSize, 0)..done];
        input[0] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(input.AsSpan(1), (ushort)history.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(input.AsSpan(3), (ushort)~history.Length);
        history.CopyTo(input.AsSpan(5));
        packed.CopyTo(input.AsSpan(5 + history.Length));

        try
        {
            using var inflate = new DeflateStream(new MemoryStream(input, 0, 5 + history.Length + packed.Length), CompressionMode.Decompress);
            Span<byte> again = stackalloc byte[4096];
            for (var left = history.Length; left > 0;)
            {
                var part = again[..Math.Min(left, again.Length)];
                inflate.ReadExactly(part);
                left -= part.Length;
            }

            inflate.ReadExactly(output[done..]);
            if (inflate.ReadByte() >= 0)
            {
                throw Damaged();
            }
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            throw Damaged();
        }
    }

    private static FormatException Damaged() => XTokens.Error("圧縮されたデータが壊れています");
}
