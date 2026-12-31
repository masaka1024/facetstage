using System.Runtime.InteropServices;
using System.Text;

namespace FacetStage.Fx;

/// <summary>The kinds of registers a parameter can lie in, with the numbers of D3DXREGISTER_SET.</summary>
internal enum RegisterSet { Bool, Int, Float, Sampler }

/// <summary>The type of a parameter as the compiler wrote it down.</summary>
/// <param name="Rows">For vectors and scalars 1.</param>
/// <param name="ColumnMajor">Each register holds a column of the matrix, not a row.</param>
/// <param name="Elements">1 when this is not an array.</param>
internal sealed record TableType(ConstantType Type, int Rows, int Columns, bool IsMatrix, bool ColumnMajor, int Elements, TableType[] Members)
{
    /// <summary>
    /// Whether all elements together have more numbers than this. A struct without any counts as one: a damaged table
    /// can hold arrays of arrays of nothing, and they take as long to go through.
    /// </summary>
    public bool IsLargerThan(int limit) => Size(limit) > limit;

    private long Size(int limit)
    {
        var size = (long)Rows * Columns;
        foreach (var member in Members)
        {
            size = Math.Min(size + member.Size(limit), limit + 1L);
        }

        return Math.Min(Math.Max(size, 1) * Elements, limit + 1L);
    }
}

/// <param name="Count">Registers the shader uses, which may be fewer than the parameter would fill.</param>
internal sealed record TableEntry(string Name, RegisterSet Set, int Register, int Count, TableType Type);

/// <summary>Reads the table of the compiler (CTAB) that says which parameter lies in which registers.</summary>
internal static class ConstantTable
{
    public const uint Tag = 0x42415443;

    private const int MaxRegisters = 8192;

    private const int EntrySize = 20;

    /// <summary>Types of types of ...: also ends a damaged table that points at itself.</summary>
    private const int MaxDepth = FxStruct.MaxDepth + 1;
    private const int MaxTypes = 100_000;

    /// <param name="words">What follows <see cref="Tag"/>. Its offsets are bytes from here.</param>
    /// <exception cref="FormatException">The table is damaged.</exception>
    public static TableEntry[] Read(ReadOnlySpan<uint> words)
    {
        var bytes = MemoryMarshal.AsBytes(words);
        var entries = new TableEntry[Checked(Int(bytes, 12), bytes.Length / EntrySize)];
        var first = Int(bytes, 16);
        var types = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            var at = first + (i * EntrySize);
            var set = Short(bytes, at + 4);
            entries[i] = new TableEntry(
                Text(bytes, Int(bytes, at)),
                set <= (int)RegisterSet.Sampler ? (RegisterSet)set : throw Damaged(),
                Checked(Short(bytes, at + 6), MaxRegisters),
                Checked(Short(bytes, at + 8), MaxRegisters),
                ReadType(bytes, Int(bytes, at + 12), 1, ref types));
        }

        return entries;
    }

    private static TableType ReadType(ReadOnlySpan<byte> bytes, int at, int depth, ref int types)
    {
        if (depth > MaxDepth || ++types > MaxTypes)
        {
            throw Damaged();
        }

        // D3DXPARAMETER_CLASS: scalar, vector, matrix by rows, matrix by columns, object, struct.
        var kind = Short(bytes, at);
        int rows = Short(bytes, at + 4), columns = Short(bytes, at + 6), elements = Math.Max(1, (int)Short(bytes, at + 8));
        if (kind != 5)
        {
            var type = Short(bytes, at + 2) switch
            {
                1 => ConstantType.Bool,
                2 => ConstantType.Int,
                _ => ConstantType.Float,
            };
            // A register has four numbers; more would end up in the next one.
            (rows, columns) = (Checked(rows, 4), Checked(columns, 4));
            var matrix = kind is 2 or 3;
            return new TableType(type, matrix ? rows : 1, columns, matrix, kind == 3, elements, []);
        }

        var members = new TableType[Checked(Short(bytes, at + 10), bytes.Length / 8)];
        var list = Int(bytes, at + 12);
        for (var i = 0; i < members.Length; i++)
        {
            members[i] = ReadType(bytes, Int(bytes, list + (i * 8) + 4), depth + 1, ref types);
        }

        return new TableType(ConstantType.Struct, 0, 0, false, false, elements, members);
    }

    private static FormatException Damaged() => new("シェーダーの定数の表を読めません。");

    private static int Checked(int count, int most) => count >= 0 && count <= most ? count : throw Damaged();

    private static int Int(ReadOnlySpan<byte> bytes, int at) => at >= 0 && at <= bytes.Length - 4 ? MemoryMarshal.Read<int>(bytes[at..]) : throw Damaged();

    private static ushort Short(ReadOnlySpan<byte> bytes, int at) => at >= 0 && at <= bytes.Length - 2 ? MemoryMarshal.Read<ushort>(bytes[at..]) : throw Damaged();

    private static string Text(ReadOnlySpan<byte> bytes, int at)
    {
        var length = at >= 0 && at < bytes.Length ? bytes[at..].IndexOf((byte)0) : -1;
        return length >= 0 ? Encoding.UTF8.GetString(bytes.Slice(at, length)) : throw Damaged();
    }
}
