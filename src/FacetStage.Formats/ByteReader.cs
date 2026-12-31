using System.Buffers.Binary;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>
/// Little-endian reader over a whole file held in memory. Every failure is a <see cref="FormatException"/>
/// that says which file kind, which section and which item could not be read.
/// </summary>
internal sealed class ByteReader
{
    private const int MaxFileSize = 512 * 1024 * 1024;

    private readonly byte[] _data;
    private readonly string _kind;
    private string _section = "ヘッダー";
    private int _position;

    public ByteReader(Stream stream, string kind, int maxSize = MaxFileSize)
    {
        _kind = kind;
        _data = ReadAll(stream, kind, maxSize);
    }

    /// <summary>Index of the item being read in the current section, or -1.</summary>
    public int Item { get; set; } = -1;

    /// <summary>Where the next byte is read. May be set back to an earlier place.</summary>
    public int Position
    {
        get => _position;
        set => _position = value >= 0 && value <= _data.Length ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public int Remaining => _data.Length - _position;

    public static byte[] ReadAll(Stream stream, string kind, int maxSize = MaxFileSize)
    {
        if (stream.CanSeek && stream.Length - stream.Position > maxSize)
        {
            throw TooLarge();
        }

        var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (memory.Length + read > maxSize)
            {
                throw TooLarge();
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();

        FormatException TooLarge() => new($"{kind}: ファイルが大きすぎます（{maxSize / 1024 / 1024} MB まで）。");
    }

    public void Section(string name)
    {
        _section = name;
        Item = -1;
    }

    public FormatException Error(string reason) => new(
        $"{_kind}: {_section}{(Item < 0 ? "" : $"の{Item + 1}番目")}を読めません（{reason}）。");

    public ReadOnlySpan<byte> Bytes(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw Error("データが途中で終わっています");
        }

        var span = _data.AsSpan(_position, count);
        _position += count;
        return span;
    }

    public byte U8() => Bytes(1)[0];
    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
    public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
    public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Bytes(4));
    public Vector2 Vec2() => new(F32(), F32());
    public Vector3 Vec3() => new(F32(), F32(), F32());
    public Vector4 Vec4() => new(F32(), F32(), F32(), F32());

    /// <summary>Rejects a count whose items cannot fit in the rest of the file, before anything is allocated.</summary>
    public int Check(long count, int minimumItemSize)
    {
        if (count < 0 || count * minimumItemSize > Remaining)
        {
            throw Error($"件数 {count} がファイルの残りに収まりません");
        }

        return (int)count;
    }

    /// <summary>Reads a 32-bit item count and checks it.</summary>
    public int Count(int minimumItemSize) => Check(I32(), minimumItemSize);

    /// <summary>Reads <paramref name="count"/> items (already checked), keeping <see cref="Item"/> current.</summary>
    public T[] Array<T>(int count, Func<T> read)
    {
        var items = new T[count];
        for (var i = 0; i < count; i++)
        {
            Item = i;
            items[i] = read();
        }

        Item = -1;
        return items;
    }
}
