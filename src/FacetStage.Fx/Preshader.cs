using System.Runtime.InteropServices;

namespace FacetStage.Fx;

/// <summary>
/// The part of a shader D3DX computes on the CPU before a draw ("preshader"): everything that depends on parameters
/// only. Its results go into constant registers of the shader. It computes with double, and unlike a GPU of
/// Direct3D 9 it knows no rule that 0 times anything is 0.
/// </summary>
internal sealed partial class Preshader
{
    private const uint LiteralTag = 0x54494C43;
    private const uint CodeTag = 0x434C5846;
    private const uint CommentMask = 0xFFFF;
    private const uint Comment = 0xFFFE;

    private const int BoolStride = 4;

    /// <summary>1 / ln 2, as D3DX has it: log2(8) is a little below 3.</summary>
    private const double Log2OfE = 1.4426950408889634;

    /// <summary>For the numbers of all tables; real ones are far smaller.</summary>
    private const int MaxNumbers = 1 << 16;

    /// <summary>Where a number comes from or goes to, as in the bytecode.</summary>
    private enum Table { Literal = 1, Input = 2, Float = 4, Bool = 5, Temp = 7 }

    private enum Op
    {
        Mov = 0x100, Neg = 0x101, Rcp = 0x103, Frc = 0x104, Exp = 0x105, Log = 0x106, Rsq = 0x107, Sin = 0x108, Cos = 0x109, Asin = 0x10A, Acos = 0x10B, Atan = 0x10C,
        Min = 0x200, Max = 0x201, Lt = 0x202, Ge = 0x203, Add = 0x204, Mul = 0x205, Atan2 = 0x206, Cmp = 0x300, Dot = 0x500, Noise = 0x502, DotSwizzle = 0x70E,
    }

    /// <param name="At">In numbers, not registers.</param>
    /// <param name="Index">
    /// Where the index comes from, empty without one: the first number, a register number, is added to the place of the
    /// second, and so on; the last is added to <paramref name="At"/>. "Table[Order[Whole]]" has Whole and Order.
    /// </param>
    /// <param name="Offset">While running: the value of the index, in numbers.</param>
    private readonly record struct Argument(Table Table, int At, (Table Table, int At)[] Index, int Offset = 0);

    /// <param name="Scalar">The first argument is one number for all components.</param>
    private sealed record Instruction(Op Op, bool Scalar, int Count, Argument[] Sources, Argument Destination);

    private readonly double[] _literals = [];
    private readonly List<Instruction> _code = [];

    private int _temps;

    /// <param name="words">What follows the tag PRES: comments with a constant table, literals and code.</param>
    /// <exception cref="FormatException">The code is damaged or has an unknown operation.</exception>
    public Preshader(ReadOnlySpan<uint> words)
    {
        // The first word is the version.
        for (var at = 1; at < words.Length && (words[at] & CommentMask) == Comment;)
        {
            var length = (int)(words[at] >> 16 & 0x7FFF);
            if (length > words.Length - at - 1)
            {
                throw Damaged();
            }

            var part = words.Slice(at + 1, length);
            at += 1 + length;
            switch (part)
            {
                case [ConstantTable.Tag, .. var table]:
                    Entries = ConstantTable.Read(table);
                    break;
                case [LiteralTag, var count, .. var numbers]:
                    _literals = count <= numbers.Length / 2 ? MemoryMarshal.Cast<uint, double>(numbers[..((int)count * 2)]).ToArray() : throw Damaged();
                    break;
                case [CodeTag, var count, .. var code]:
                    ReadCode((int)Math.Min(count, int.MaxValue), code);
                    break;
            }
        }

        InputRegisters = Entries.Select(entry => entry.Register + entry.Count).DefaultIfEmpty().Max();
        if (Entries.Any(entry => entry.Set != RegisterSet.Float))
        {
            throw Damaged();
        }

        foreach (var instruction in _code)
        {
            Check(instruction);
        }
    }

    /// <summary>Its parameters and the registers they have in its own input.</summary>
    public TableEntry[] Entries { get; } = [];

    /// <summary>Float registers it needs as input.</summary>
    public int InputRegisters { get; }

    /// <summary>One more than the highest float register it writes.</summary>
    public int FloatRegisters { get; private set; }

    /// <summary>One more than the highest bool register it writes.</summary>
    public int BoolRegisters { get; private set; }

    /// <summary>
    /// The numbers of float registers that can become infinite or NaN from finite parameters, counted as in
    /// <see cref="Run"/>: what comes from a division, a root, a power and the like.
    /// </summary>
    public HashSet<int> WildResults()
    {
        var temps = new bool[_temps];
        var results = new HashSet<int>();
        foreach (var (op, scalar, count, sources, destination) in _code)
        {
            // A scalar product or a noise writes one number, whatever its count says; the temporaries behind it stay as they are.
            var isDot = op is Op.Dot or Op.DotSwizzle;
            for (var i = 0; i < (isDot || op == Op.Noise ? 1 : count); i++)
            {
                var wild = op is Op.Rcp or Op.Rsq or Op.Exp or Op.Asin or Op.Acos or Op.Noise
                    || (isDot
                        ? sources.Any(source => Enumerable.Range(source.At, op == Op.Dot ? count : 1).Any(place => IsWild(source, place)))
                        : sources.Where((source, k) => IsWild(source, source.At + (scalar && k == 0 ? 0 : i))).Any());
                switch (destination.Table)
                {
                    case Table.Temp:
                        temps[destination.At + i] = wild && op is not (Op.Lt or Op.Ge);
                        break;
                    case Table.Float when wild:
                        results.Add(destination.At + i);
                        break;
                }
            }
        }

        return results;

        bool IsWild(Argument source, int place) => source.Table switch
        {
            Table.Temp => place < _temps && temps[place],
            Table.Literal when source.Index.Length > 0 => !_literals.All(double.IsFinite), // the index can reach every one
            Table.Literal => place < _literals.Length && !double.IsFinite(_literals[place]),
            _ => false,
        };
    }

    /// <summary>Whether it computes this bool register.</summary>
    public bool WritesBool(int register) =>
        _code.Any(instruction => instruction.Destination is { Table: Table.Bool } destination && destination.At == register * BoolStride);

    /// <param name="input">Four numbers for each of <see cref="InputRegisters"/>.</param>
    /// <param name="floats">The float registers of the shader, four numbers each.</param>
    /// <param name="bools">The bool registers of the shader.</param>
    public void Run(ReadOnlySpan<float> input, Span<float> floats, Span<bool> bools)
    {
        Span<double> temps = _temps <= 256 ? stackalloc double[_temps] : new double[_temps];
        Span<double> values = stackalloc double[3];
        foreach (var (op, scalar, count, arguments, destination) in _code)
        {
            // "mul r0, l2[r0.x].z, r4": an index is read once, before the result overwrites it.
            var sources = arguments;
            if (Array.Exists(arguments, argument => argument.Index.Length > 0))
            {
                sources = [.. arguments];
                foreach (ref var source in sources.AsSpan())
                {
                    source = source with { Offset = Resolve(source.Index, input, temps) };
                }
            }

            if (op is Op.Dot or Op.DotSwizzle)
            {
                double sum = 0;
                for (var i = 0; i < (op == Op.Dot ? count : sources.Length / 2); i++)
                {
                    var (a, b) = op == Op.Dot ? (sources[0], sources[1]) : (sources[i], sources[i + (sources.Length / 2)]);
                    var place = op == Op.Dot ? i : 0;
                    sum += Read(a, scalar ? 0 : place, input, temps) * Read(b, place, input, temps);
                }

                Write(destination, 0, sum, floats, bools, temps);
                continue;
            }

            if (op == Op.Noise)
            {
                for (var i = 0; i < 3; i++)
                {
                    values[i] = i < count ? Read(sources[0], scalar ? 0 : i, input, temps) : 0;
                }

                Write(destination, 0, PerlinNoise.At((float)values[0], (float)values[1], (float)values[2]), floats, bools, temps);
                continue;
            }

            for (var i = 0; i < count; i++)
            {
                for (var k = 0; k < sources.Length; k++)
                {
                    values[k] = Read(sources[k], scalar && k == 0 ? 0 : i, input, temps);
                }

                Write(destination, i, Compute(op, values[0], values[1], values[2]), floats, bools, temps);
            }
        }
    }

    /// <summary>Every line is measured, see the rules "Cpu..." and "Operation..." of the tests.</summary>
    private static double Compute(Op op, double x, double y, double z) => op switch
    {
        Op.Mov => x,
        Op.Neg => -x,
        Op.Rcp => 1 / x,
        Op.Frc => x - Math.Floor(x),
        Op.Exp => Runtime.Pow(2, x),
        Op.Log => x == 0 ? 0 : Runtime.Log(Math.Abs(x)) * Log2OfE,
        Op.Rsq => 1 / Math.Sqrt(Math.Abs(x)),
        Op.Sin => Runtime.Sin(x),
        Op.Cos => Runtime.Cos(x),
        Op.Asin => Runtime.Asin(x),
        Op.Acos => Runtime.Acos(x),
        Op.Atan => Runtime.Atan(x),
        Op.Min => x < y ? x : y,
        Op.Max => x > y ? x : y,
        Op.Lt => x < y ? 1 : 0,
        Op.Ge => x >= y ? 1 : 0,
        Op.Add => x + y,
        Op.Mul => x * y,
        Op.Atan2 => Runtime.Atan2(x, y),
        _ => x >= 0 ? y : z,
    };

    private static FormatException Damaged() => new("シェーダーの、CPUで計算する部分を読めません。");

    private double Read(Argument argument, int component, ReadOnlySpan<float> input, Span<double> temps) =>
        Read(argument.Table, argument.At + component, argument.Index.Length > 0 ? argument.Offset : null, input, temps);

    /// <param name="offset">The value of the index; null without one.</param>
    private double Read(Table table, int at, int? offset, ReadOnlySpan<float> input, Span<double> temps)
    {
        if (offset is { } distance)
        {
            // Outside of its input D3DX starts again at the next power of two, and finds 0 between the two. For the
            // literals it takes the remainder by their count, without a sign: before the first is not the last.
            var place = unchecked((uint)(at + distance));
            at = (int)(table == Table.Literal
                ? place % (uint)_literals.Length
                : place & ((System.Numerics.BitOperations.RoundUpToPowerOf2((uint)InputRegisters) * 4) - 1));
        }

        return table switch
        {
            Table.Literal => _literals[at],
            Table.Temp => temps[at],
            _ => (uint)at < (uint)input.Length ? input[at] : 0,
        };
    }

    /// <summary>The value of an index as a distance in numbers; 0 without one.</summary>
    private int Resolve((Table Table, int At)[] index, ReadOnlySpan<float> input, Span<double> temps)
    {
        int? offset = null;
        foreach (var (table, at) in index)
        {
            offset = Offset(Read(table, at, offset, input, temps));
        }

        return offset ?? 0;
    }

    /// <summary>
    /// D3DX cuts the register number off toward zero, to 64 bits (0 when it does not fit), and keeps the lower 32.
    /// </summary>
    private static int Offset(double register) =>
        register is > long.MinValue and < -(double)long.MinValue ? unchecked((int)(long)register * 4) : 0;

    private static void Write(Argument destination, int component, double value, Span<float> floats, Span<bool> bools, Span<double> temps)
    {
        var at = destination.At + component;
        switch (destination.Table)
        {
            case Table.Temp:
                temps[at] = value;
                break;
            case Table.Float:
                floats[at] = (float)value;
                break;
            default:
                bools[at / BoolStride] = value != 0;
                break;
        }
    }

    private void ReadCode(int count, ReadOnlySpan<uint> words)
    {
        for (var i = 0; i < count; i++)
        {
            if (words.Length < 2)
            {
                throw Damaged();
            }

            var op = (Op)(words[0] >> 20 & 0x7FF);
            if (!Enum.IsDefined(op))
            {
                throw Sm3Shader.Unsupported($"シェーダーの、CPUで計算する命令 {(int)op:x} ");
            }

            var sources = new Argument[(int)Math.Min(words[1], (uint)words.Length)];
            var (scalar, components) = ((words[0] & 0x80000000) != 0, (int)(words[0] & 0xFFFF));
            words = words[2..];
            for (var k = 0; k < sources.Length; k++)
            {
                sources[k] = ReadArgument(ref words);
            }

            _code.Add(new Instruction(op, scalar, components, sources, ReadArgument(ref words)));
        }
    }

    private static Argument ReadArgument(ref ReadOnlySpan<uint> words)
    {
        // The number of steps of the index, a table and a place for each, then the table and the place themselves.
        if (words.Length < 3 || words[0] > (uint)(words.Length - 3) / 2)
        {
            throw Damaged();
        }

        var index = new (Table, int)[(int)words[0]];
        words = words[1..];
        foreach (ref var step in index.AsSpan())
        {
            step = ((Table)words[0], Place(words[1]));
            words = words[2..];
        }

        var argument = new Argument((Table)words[0], Place(words[1]), index);
        words = words[2..];
        return argument;

        static int Place(uint at) => at < MaxNumbers ? (int)at : throw Damaged();
    }

    private void Check(Instruction instruction)
    {
        var (op, scalar, count, sources, destination) = instruction;
        var wanted = op switch
        {
            Op.Cmp => 3,
            Op.DotSwizzle => sources.Length / 2 * 2,
            Op.Dot or (>= Op.Min and <= Op.Atan2) => 2,
            _ => 1,
        };
        if (sources.Length != wanted || count is < 1 or > 4)
        {
            throw Damaged();
        }

        for (var i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            var end = source.At + (op == Op.DotSwizzle || (scalar && i == 0) ? 1 : count);
            for (var k = 0; k < source.Index.Length; k++)
            {
                CheckSource(source.Index[k].Table, source.Index[k].At + 1, k > 0);
            }

            CheckSource(source.Table, end, source.Index.Length > 0);
        }

        if (destination.Index.Length > 0)
        {
            throw Damaged();
        }

        switch (destination.Table)
        {
            case Table.Temp:
                _temps = Math.Max(_temps, destination.At + count);
                break;
            case Table.Float:
                FloatRegisters = Math.Max(FloatRegisters, (destination.At + count + 3) / 4);
                break;
            case Table.Bool:
                // Each takes the place of a whole register.
                BoolRegisters = count == 1 && destination.At % BoolStride == 0 ? Math.Max(BoolRegisters, (destination.At / BoolStride) + 1) : throw Damaged();
                break;
            default:
                throw Damaged();
        }
    }

    /// <param name="end">Behind the last place it reads.</param>
    private void CheckSource(Table table, int end, bool isIndexed)
    {
        var known = table switch
        {
            // With an index it is an array of literals: a local array, or the choice of a component by number.
            Table.Literal => end <= _literals.Length,
            Table.Temp => !isIndexed,
            Table.Input => true,
            _ => false,
        };
        if (!known)
        {
            throw Damaged();
        }

        if (table == Table.Temp)
        {
            _temps = Math.Max(_temps, end);
        }
    }

    /// <summary>
    /// The functions of the C library of Windows, which D3DX9_43.dll calls. Those of .NET differ from them in the last
    /// bit of some results, and floor() or an index makes a whole number of that.
    /// </summary>
    private static partial class Runtime
    {
        private const string Library = "msvcrt.dll";

        [LibraryImport(Library, EntryPoint = "pow"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Pow(double x, double y);

        [LibraryImport(Library, EntryPoint = "log"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Log(double x);

        [LibraryImport(Library, EntryPoint = "sin"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Sin(double x);

        [LibraryImport(Library, EntryPoint = "cos"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Cos(double x);

        [LibraryImport(Library, EntryPoint = "asin"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Asin(double x);

        [LibraryImport(Library, EntryPoint = "acos"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Acos(double x);

        [LibraryImport(Library, EntryPoint = "atan"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Atan(double x);

        [LibraryImport(Library, EntryPoint = "atan2"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial double Atan2(double x, double y);
    }
}
