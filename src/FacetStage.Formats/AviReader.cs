using System.Buffers.Binary;

namespace FacetStage.Formats;

/// <summary>
/// Reads the pictures of an AVI file, as they are in it. Nothing in the file is trusted: a file that is cut off, or has no index or a wrong one, gives the
/// pictures that can be found. The sound is not read.
/// </summary>
public sealed class AviReader : IDisposable
{
    private const string Kind = "AVI";
    private const int MaxHeader = 64 << 20, IndexHead = 32;

    private static readonly uint Riff = AviFormat.Code("RIFF"), List = AviFormat.Code("LIST"), Movi = AviFormat.Code("movi"), Rec = AviFormat.Code("rec ");

    /// <param name="Position">Of the data, 8 bytes behind the name.</param>
    private readonly record struct Picture(long Position, int Size, bool IsKey);

    private readonly Stream _stream;
    private readonly long _length;
    private readonly List<Picture> _pictures = [];

    /// <summary>Which stream of the file has the pictures.</summary>
    private int _number = -1;

    private AviReader(Stream stream)
    {
        (_stream, _length) = (stream, stream.Length);
        var (header, movi) = FindLists();
        (Video, var parts) = ReadHeader(header);
        if (movi < 0)
        {
            throw NoPictures();
        }

        ReadNewIndex(parts);
        if (!HasRightEnds())
        {
            _pictures.Clear();
            ReadOldIndex(movi);
        }

        if (!HasRightEnds())
        {
            _pictures.Clear();
        }

        // Behind the last picture of the index there can be more, when the end of the file with the other indexes is missing.
        Scan(_pictures.Count == 0 ? movi : _pictures.Max(p => p.Position + p.Size + (p.Size & 1)));
        if (_pictures.Count == 0)
        {
            throw NoPictures();
        }
    }

    public AviVideo Video { get; }

    /// <summary>How many pictures are really there, whatever the header says.</summary>
    public int Count => _pictures.Count;

    /// <param name="stream">A seekable one, with the file from its beginning. It belongs to the reader from now on, also when this throws.</param>
    /// <exception cref="FormatException">This is not an AVI file, or no picture can be found.</exception>
    public static AviReader Open(Stream stream)
    {
        try
        {
            return stream.CanSeek ? new AviReader(stream) : throw new ArgumentException("The stream must be seekable.", nameof(stream));
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Whether the picture can be shown without those before it. Without an index only the first is said to be one, unless there is no compression. An empty one never is.</summary>
    public bool IsKey(int picture) => _pictures[picture] is { IsKey: true, Size: > 0 };

    /// <summary>How many bytes <see cref="Read(int)"/> gives.</summary>
    public int SizeOf(int picture) => _pictures[picture].Size;

    /// <summary>One picture as <see cref="AviVideo.Format"/> says. It is empty when it is the same as the one before.</summary>
    /// <exception cref="FormatException">It is not where the index says.</exception>
    public byte[] Read(int picture)
    {
        byte[] bytes = [];
        return Read(picture, ref bytes).ToArray();
    }

    /// <summary>The same for many pictures, which then need no new memory.</summary>
    /// <param name="buffer">Becomes a larger one when it is too small.</param>
    /// <returns>A part of the buffer.</returns>
    /// <exception cref="FormatException">It is not where the index says.</exception>
    public ReadOnlySpan<byte> Read(int picture, ref byte[] buffer)
    {
        var (position, size, _) = _pictures[picture];
        if (size == 0)
        {
            return [];
        }

        if (size > Array.MaxLength || !IsPictureAt(position - 8))
        {
            throw new FormatException($"{Kind}: 絵の{picture + 1}番目を読めません（中身が壊れています）。");
        }

        if (buffer.Length < size)
        {
            buffer = new byte[size];
        }

        ReadAt(position, buffer.AsSpan(0, size));
        return buffer.AsSpan(0, size);
    }

    public void Dispose() => _stream.Dispose();

    private static FormatException NoPictures() => new($"{Kind}: ファイルを読めません（絵がありません）。");

    private static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    private void ReadAt(long position, Span<byte> bytes)
    {
        _stream.Position = position;
        _stream.ReadExactly(bytes);
    }

    /// <summary>Whether this is the name of a chunk with a picture. 'pc' changes colours, 'ix' is an index.</summary>
    private bool IsPicture(uint name) =>
        (ushort)name == (('0' + (_number / 10)) | (('0' + (_number % 10)) << 8)) && AviFormat.IsName(name) && name >> 16 is not (('p' | ('c' << 8)) or ('i' | ('x' << 8)));

    private bool IsPictureAt(long position)
    {
        Span<byte> name = stackalloc byte[4];
        ReadAt(position, name);
        return IsPicture(U32(name));
    }

    /// <returns>The list with the header, as far as it is there, and where the first list of pictures begins, or -1.</returns>
    private (byte[] Header, long Movi) FindLists()
    {
        var head = new byte[Math.Min(_length, 12)];
        ReadAt(0, head);
        var r = new ByteReader(new MemoryStream(head), Kind);
        var isRiff = r.Bytes(4).SequenceEqual("RIFF"u8);
        r.Bytes(4);    // the size, often wrong
        if (!r.Bytes(4).SequenceEqual("AVI "u8) || !isRiff)
        {
            throw r.Error("AVIファイルではありません");
        }

        byte[] header = [];
        for (var at = 12L; at + 12 <= _length;)
        {
            ReadAt(at, head);
            var (name, size, kind) = (U32(head), U32(head.AsSpan(4)), U32(head.AsSpan(8)));
            if (name == List && kind == Movi)
            {
                return (header, at);
            }

            if (name == List && kind == AviFormat.Code("hdrl") && header.Length == 0)
            {
                header = new byte[Math.Min(Math.Min(Math.Max(size, 4) - 4, _length - at - 12), MaxHeader)];
                ReadAt(at + 12, header);
            }
            else if (!AviFormat.IsName(name))
            {
                break;
            }

            at += 8L + size + (size & 1);
        }

        return (header, -1);
    }

    /// <returns>The format, and the list of the indexes, empty when there is none.</returns>
    private (AviVideo Video, byte[] Parts) ReadHeader(byte[] header)
    {
        var r = new ByteReader(new MemoryStream(header), Kind);
        var (streams, microseconds, scale, rate) = (0, 0u, 0u, 0u);
        byte[]? format = null;
        byte[] parts = [];
        while (r.Remaining >= 8)
        {
            var name = (uint)r.I32();
            var size = (uint)r.I32();
            var count = (int)Math.Min(size, r.Remaining);
            var next = r.Position + (int)Math.Min(count + (size & 1), r.Remaining);
            var isMine = _number >= 0 && _number == streams - 1;
            switch (AviFormat.Name(name))
            {
                case "LIST" when count >= 4 && r.Bytes(4).SequenceEqual("strl"u8):
                    continue;
                case "avih" when count >= 4:
                    microseconds = (uint)r.I32();
                    break;
                case "strh":
                    streams++;
                    if (_number < 0 && count >= 4 && r.Bytes(4).SequenceEqual("vids"u8))
                    {
                        _number = streams - 1;
                        r.Section("絵の速さ");
                        r.Bytes(16);
                        (scale, rate) = ((uint)r.I32(), (uint)r.I32());
                    }

                    break;
                case "strf" when isMine && format is null:
                    format = r.Bytes(count).ToArray();
                    break;
                case "indx" when isMine && parts.Length == 0:
                    parts = r.Bytes(count).ToArray();
                    break;
            }

            r.Position = next;
        }

        if (_number is < 0 or > 99)
        {
            throw NoPictures();
        }

        if (scale == 0 || rate == 0)
        {
            (scale, rate) = (microseconds, 1_000_000);
        }

        r.Section("絵の速さ");
        while (scale > int.MaxValue || rate > int.MaxValue)
        {
            (scale, rate) = (scale >> 1, rate >> 1);
        }

        return scale == 0 || rate == 0 ? throw r.Error("1秒の枚数がありません") : (ReadFormat(format ?? [], (int)rate, (int)scale), parts);
    }

    private static AviVideo ReadFormat(byte[] format, int rate, int scale)
    {
        var r = new ByteReader(new MemoryStream(format), Kind);
        r.Section("絵の形");
        var size = r.I32();
        if (size < AviFormat.HeaderSize || size > format.Length)
        {
            throw r.Error("データが途中で終わっています");
        }

        var (width, height) = (r.I32(), Math.Abs((long)r.I32()));    // negative: the top row first
        r.Bytes(2);
        int bits = r.U16();
        var compression = (uint)r.I32();
        try
        {
            ImageCheck.Size(width, height);
        }
        catch (FormatException error)
        {
            throw r.Error(error.Message);
        }

        return new AviVideo(width, (int)height, bits, compression, [.. format], rate, scale);
    }

    /// <returns>False when it is not within the file, or too large.</returns>
    private bool Add(long position, uint size, bool isKey)
    {
        if (position < 20 || size > int.MaxValue || position > _length - size)
        {
            return false;
        }

        _pictures.Add(new Picture(position, (int)size, isKey));
        return true;
    }

    /// <summary>Whether there are pictures, and the first and the last are where the index says. The others are looked at when they are read.</summary>
    private bool HasRightEnds() => _pictures.Count > 0 && IsPictureAt(_pictures[0].Position - 8) && IsPictureAt(_pictures[^1].Position - 8);

    /// <summary>The indexes of all parts, up to the first that is not there. They must follow each other, so there cannot be more entries than the file has room for.</summary>
    private void ReadNewIndex(ReadOnlySpan<byte> parts)
    {
        const int Head = 24, Entry = 16;
        if (parts.Length < Head || BinaryPrimitives.ReadUInt16LittleEndian(parts) != Entry / 4 || parts[3] != 0)
        {
            return;
        }

        var count = Math.Min(U32(parts[4..]), (parts.Length - Head) / Entry);
        Span<byte> head = stackalloc byte[IndexHead];
        var free = 12L;
        for (var i = 0; i < count; i++)
        {
            var position = BinaryPrimitives.ReadInt64LittleEndian(parts[(Head + (i * Entry))..]);
            if (position < free || position > _length - IndexHead)
            {
                return;
            }

            ReadAt(position, head);
            var size = U32(head[4..]);
            int step = BinaryPrimitives.ReadUInt16LittleEndian(head[8..]) * 4;
            if ((ushort)U32(head) != ('i' | ('x' << 8)) || head[11] != 1 || step < 8 || size < IndexHead - 8)
            {
                return;
            }

            free = position + 8 + size;
            var entries = U32(head[12..]);
            var there = Math.Min(entries, (Math.Min(free, _length) - position - IndexHead) / step);
            if (!ReadEntries(position + IndexHead, there, step, BinaryPrimitives.ReadInt64LittleEndian(head[20..])) || there < entries)
            {
                return;
            }
        }
    }

    private bool ReadEntries(long position, long count, int step, long start)
    {
        var buffer = new byte[Math.Min(count, 4096) * step];
        for (long done = 0; done < count;)
        {
            var some = (int)Math.Min(count - done, 4096);
            ReadAt(position + (done * step), buffer.AsSpan(0, some * step));
            for (var i = 0; i < some; i++)
            {
                var (offset, size) = (U32(buffer.AsSpan(i * step)), U32(buffer.AsSpan((i * step) + 4)));
                if (!Add(start + offset, size & ~AviFormat.NoKey, (size & AviFormat.NoKey) == 0))
                {
                    return false;
                }
            }

            done += some;
        }

        return true;
    }

    /// <summary>The index behind the first list of pictures. Its places count from the word "movi", with some programs from the beginning of the file.</summary>
    private void ReadOldIndex(long movi)
    {
        const int Entry = 16;
        Span<byte> head = stackalloc byte[8];
        ReadAt(movi, head);
        var at = movi + 8 + U32(head[4..]);
        at += at & 1;
        if (at > _length - 8)
        {
            return;
        }

        ReadAt(at, head);
        if (U32(head) != AviFormat.Code("idx1"))
        {
            return;
        }

        long? start = null;
        var count = Math.Min(U32(head[4..]), _length - at - 8) / Entry;
        var buffer = new byte[Math.Min(count, 4096) * Entry];
        for (long done = 0; done < count;)
        {
            var some = (int)Math.Min(count - done, 4096);
            ReadAt(at + 8 + (done * Entry), buffer.AsSpan(0, some * Entry));
            for (var i = 0; i < some; i++)
            {
                var entry = buffer.AsSpan(i * Entry, Entry);
                if (!IsPicture(U32(entry)))
                {
                    continue;
                }

                var offset = U32(entry[8..]);
                start ??= movi + 8 + offset <= _length - 4 && IsPictureAt(movi + 8 + offset) ? movi + 8 : 0;
                if (!Add(start.Value + offset + 8, U32(entry[12..]), (U32(entry[4..]) & AviFormat.OldKey) != 0))
                {
                    return;
                }
            }

            done += some;
        }
    }

    /// <summary>
    /// Goes from chunk to chunk up to the first that is not whole. It enters the lists with pictures instead of believing in their sizes, which are missing
    /// when the program that wrote them ended too early.
    /// </summary>
    private void Scan(long at)
    {
        Span<byte> head = stackalloc byte[12];
        while (at <= _length - 8)
        {
            ReadAt(at, head[..8]);
            var (name, size) = (U32(head), U32(head[4..]));
            if (name == Riff || name == List)
            {
                if (at > _length - 12)
                {
                    return;
                }

                ReadAt(at, head);
                if (name == Riff || U32(head[8..]) == Movi || U32(head[8..]) == Rec)
                {
                    at += 12;
                    continue;
                }
            }
            else if (IsPicture(name))
            {
                if (!Add(at + 8, size, Video.Compression == 0 || _pictures.Count == 0))
                {
                    return;
                }
            }
            else if (!AviFormat.IsName(name))
            {
                return;
            }

            at += 8L + size + (size & 1);
        }
    }
}
