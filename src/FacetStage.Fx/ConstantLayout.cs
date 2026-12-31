using System.Globalization;
using System.Runtime.InteropServices;

namespace FacetStage.Fx;

public enum ConstantType { Float, Int, Bool, Struct }

/// <summary>
/// The parameters of an effect one shader needs, directly or for what is computed before the draw. To use it:
/// <see cref="CreateValues"/>, then <see cref="ConstantEntry.Write"/> for each parameter the application
/// knows, then <see cref="ConstantValues.Finish"/> for the bytes of the constant buffer.
/// </summary>
public sealed class ConstantLayout
{
    private const int RegisterSize = 4;

    private readonly ConstantEntry[] _entries;
    private readonly uint[] _initial;
    private readonly float[] _initialInput;

    /// <summary>Where the parameters lie as float, in the constant buffer and in what is computed from.</summary>
    private readonly int[] _floatPlaces;
    private readonly int[] _inputPlaces;

    private ConstantLayout(ConstantEntry[] entries, uint[] initial, float[] initialInput)
    {
        _entries = entries;
        _floatPlaces = PlacesOf(false);
        _inputPlaces = PlacesOf(true);
        _initial = initial;
        _initialInput = initialInput;

        int[] PlacesOf(bool isInput) => [.. entries.SelectMany(entry => entry.Places)
            .Where(place => place.Set == RegisterSet.Float && place.IsInput == isInput).SelectMany(place => place.Offsets).Where(offset => offset >= 0)];
    }

    public static ConstantLayout Empty { get; } = new([], [], []);

    /// <summary>n of the register bn.</summary>
    public int Register => PassBridge.ConstantRegister;

    /// <summary>Of the constant buffer in bytes; 0 when the shader has none.</summary>
    public int Size => _initial.Length * 4;

    /// <summary>One entry for each parameter this shader depends on.</summary>
    public IReadOnlyList<ConstantEntry> Entries => _entries;

    /// <summary>What computes further registers from the values, or null.</summary>
    internal Preshader? Preshader { get; private init; }

    /// <summary>Number of the first bool register, counted in registers from the start of the buffer.</summary>
    internal int BoolStart { get; private init; }

    /// <summary>The entry of a parameter. Takes the exact name; <see cref="FxEffect.FindParam"/> knows it.</summary>
    public ConstantEntry? Find(string name) => Array.Find(_entries, entry => entry.Name == name);

    /// <summary>A new set of values, those from the effect file.</summary>
    public ConstantValues CreateValues() => new(this, [.. _initial], [.. _initialInput]);

    /// <summary>Whether a parameter has a number in it that is infinite or NaN and that the shader reads.</summary>
    internal bool HasNonFinite(ConstantValues values)
    {
        foreach (var place in _floatPlaces)
        {
            if (!float.IsFinite(BitConverter.UInt32BitsToSingle(values.Registers[place])))
            {
                return true;
            }
        }

        foreach (var place in _inputPlaces)
        {
            if (!float.IsFinite(values.Input[place]))
            {
                return true;
            }
        }

        return false;
    }

    internal void Reset(ConstantValues values)
    {
        _initial.CopyTo(values.Registers, 0);
        _initialInput.CopyTo(values.Input, 0);
    }

    /// <param name="defaults">See <see cref="CompiledEffect.Defaults"/>.</param>
    /// <exception cref="FormatException">A parameter lies in a way that is not supported.</exception>
    internal static ConstantLayout Create(Sm3Shader shader, Sm3Writer writer, IReadOnlyDictionary<string, uint[]> defaults)
    {
        var intStart = writer.FloatRegisters;
        var boolStart = intStart + writer.IntRegisters;
        var initial = new uint[(boolStart + writer.BoolRegisters) * RegisterSize];
        if (writer.HasRelativeConstants)
        {
            foreach (var (register, numbers) in writer.Literals)
            {
                MemoryMarshal.Cast<float, uint>(numbers).CopyTo(initial.AsSpan(register * RegisterSize));
            }
        }

        var entries = new Dictionary<string, ConstantEntry>();
        foreach (var entry in shader.Table.Where(entry => entry.Set != RegisterSet.Sampler))
        {
            var (start, end) = entry.Set switch
            {
                RegisterSet.Float => (0, intStart),
                RegisterSet.Int => (intStart, boolStart),
                _ => (boolStart, initial.Length / RegisterSize),
            };
            var first = start + entry.Register;
            Add(entry, first, Math.Min(entry.Count, end - first), false);
            if (entry.Set == RegisterSet.Int && entry.Type.Columns == 1)
            {
                // A loop counts from 0 in steps of 1; the parameter only says how often.
                for (var register = first; register < Math.Min(first + entry.Count, end); register++)
                {
                    initial[(register * RegisterSize) + 2] = 1;
                }
            }
        }

        var preshader = shader.Preshader;
        foreach (var entry in preshader?.Entries ?? [])
        {
            Add(entry, entry.Register, entry.Count, true);
        }

        var layout = new ConstantLayout([.. entries.Values], initial, new float[(preshader?.InputRegisters ?? 0) * RegisterSize])
        {
            Preshader = preshader,
            BoolStart = boolStart,
        };
        var values = new ConstantValues(layout, layout._initial, layout._initialInput);
        foreach (var entry in layout.Entries)
        {
            entry.Store(values, defaults.TryGetValue(entry.Name, out var numbers) ? numbers : throw new FormatException($"パラメーター「{entry.Name}」の初期値がありません。"));
        }

        return layout;

        void Add(TableEntry entry, int first, int count, bool isInput)
        {
            ConstantPlace.CheckSize(entry);
            if (!entries.TryGetValue(entry.Name, out var target))
            {
                entries.Add(entry.Name, target = new ConstantEntry(entry.Name, entry.Type));
            }

            target.Places.Add(ConstantPlace.Create(entry, first, count, isInput));
        }
    }
}

/// <summary>The values of all parameters of one shader for one draw. Not for several threads.</summary>
public sealed class ConstantValues
{
    private readonly ConstantLayout _layout;
    private uint[]? _finished;

    internal ConstantValues(ConstantLayout layout, uint[] registers, float[] input)
    {
        _layout = layout;
        Registers = registers;
        Input = input;
    }

    /// <summary>The constant buffer, still without what is computed from the parameters.</summary>
    internal uint[] Registers { get; }

    /// <summary>The parameters the computation reads.</summary>
    internal float[] Input { get; }

    /// <summary>
    /// After <see cref="Finish"/>: whether a parameter the shader reads was infinite or NaN. The shader then may give
    /// NaN where Direct3D 9 gives 0, because 0 times such a parameter is not guarded. Worth one warning per effect.
    /// What is computed from finite parameters does not count, that is guarded.
    /// </summary>
    public bool HasNonFinite { get; private set; }

    /// <summary>
    /// The bytes for the constant buffer <see cref="ConstantLayout.Register"/>. Direct3D 9 effects compute a part of
    /// their shaders before the draw, from the parameters; that happens here, so values written later need another
    /// call. The values can go on being changed.
    /// </summary>
    public byte[] Finish() => FinishHere().ToArray();

    /// <summary>As <see cref="Finish"/>, but the bytes are only good until the next call.</summary>
    public ReadOnlySpan<byte> FinishHere()
    {
        HasNonFinite = _layout.HasNonFinite(this);
        var buffer = _finished ??= new uint[Registers.Length];
        Registers.CopyTo(buffer, 0);
        if (_layout.Preshader is { } preshader)
        {
            Span<bool> flags = stackalloc bool[preshader.BoolRegisters];
            preshader.Run(Input, MemoryMarshal.Cast<uint, float>(buffer.AsSpan()), flags);
            for (var i = 0; i < flags.Length; i++)
            {
                // Only the results differ from call to call; which registers they are does not.
                if (preshader.WritesBool(i))
                {
                    buffer[(_layout.BoolStart + i) * 4] = flags[i] ? 1u : 0;
                }
            }
        }

        return MemoryMarshal.AsBytes(buffer.AsSpan());
    }

    /// <summary>Back to the values from the effect file, as <see cref="ConstantLayout.CreateValues"/> gives them.</summary>
    public void Reset() => _layout.Reset(this);
}

/// <summary>One parameter a shader depends on.</summary>
public sealed class ConstantEntry
{
    private readonly TableType _type;

    /// <summary>The type of each number, for structs with members of several types.</summary>
    private readonly ConstantType[] _types;

    internal ConstantEntry(string name, TableType type)
    {
        Name = name;
        _type = type;
        _types = [.. ConstantPlace.Numbers(type)];
    }

    public string Name { get; }

    public ConstantType Type => _type.Type;

    /// <summary>1 for scalars and vectors, 0 for structs.</summary>
    public int Rows => _type.Rows;

    public int Columns => _type.Columns;

    /// <summary>0 when this is not an array.</summary>
    public int Elements => _type.Elements > 1 ? _type.Elements : 0;

    /// <summary>How many numbers it has in all.</summary>
    public int Count => _types.Length;

    /// <summary>The same parameter can be needed by the shader itself and by what is computed before.</summary>
    internal List<ConstantPlace> Places { get; } = [];

    /// <summary>
    /// Writes numbers in the order of the effect file: element after element, a matrix row by row as in D3DXMATRIX
    /// (row vectors, <c>mul(v, M)</c>), a struct member by member. As in D3DX a whole number loses its fraction, and a
    /// bool is true for anything but 0. Fewer numbers than fit leave the rest alone, further ones are ignored.
    /// </summary>
    public void Write(ConstantValues values, ReadOnlySpan<float> numbers)
    {
        var count = Math.Min(numbers.Length, Count);
        Span<uint> bits = count <= 1024 ? stackalloc uint[count] : new uint[count];
        for (var i = 0; i < count; i++)
        {
            bits[i] = _types[i] switch
            {
                ConstantType.Float => BitConverter.SingleToUInt32Bits(numbers[i]),
                ConstantType.Bool => numbers[i] != 0 ? 1u : 0,
                _ => (uint)(int)numbers[i],
            };
        }

        Store(values, bits);
    }

    /// <param name="numbers">32 bits of the type each number has.</param>
    internal void Store(ConstantValues values, ReadOnlySpan<uint> numbers)
    {
        foreach (var place in Places)
        {
            for (var i = 0; i < Math.Min(numbers.Length, place.Offsets.Length); i++)
            {
                var offset = place.Offsets[i];
                if (offset < 0)
                {
                    continue;
                }

                var number = numbers[i];
                if (place.Set == RegisterSet.Float)
                {
                    // Float registers hold everything as float.
                    var value = _types[i] switch
                    {
                        ConstantType.Float => BitConverter.UInt32BitsToSingle(number),
                        ConstantType.Bool => number != 0 ? 1 : 0,
                        _ => (int)number,
                    };
                    if (place.IsInput)
                    {
                        values.Input[offset] = value;
                    }
                    else
                    {
                        values.Registers[offset] = BitConverter.SingleToUInt32Bits(value);
                    }
                }
                else
                {
                    var whole = _types[i] == ConstantType.Float ? (uint)(int)BitConverter.UInt32BitsToSingle(number) : number;
                    values.Registers[offset] = place.Set == RegisterSet.Bool ? (whole != 0 ? 1u : 0) : whole;
                }
            }
        }
    }

    /// <summary>For tests: the numbers as the registers hold them; null for one that lies in none.</summary>
    internal float?[] Read(ConstantValues values)
    {
        var result = new float?[Count];
        foreach (var place in Places)
        {
            for (var i = 0; i < place.Offsets.Length; i++)
            {
                if (place.Offsets[i] is >= 0 and var offset)
                {
                    result[i] = place.IsInput ? values.Input[offset]
                        : place.Set == RegisterSet.Float ? BitConverter.UInt32BitsToSingle(values.Registers[offset])
                        : (int)values.Registers[offset];
                }
            }
        }

        return result;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Type}{Rows}x{Columns}[{Elements}] {Name}");
}

/// <summary>Where the numbers of a parameter lie in one table of registers.</summary>
/// <param name="Offsets">For each number its place, counted in numbers; -1 for one the shader does not read.</param>
/// <param name="IsInput">In <see cref="ConstantValues.Input"/> instead of the constant buffer.</param>
internal sealed record ConstantPlace(RegisterSet Set, int[] Offsets, bool IsInput)
{
    private const int MaxNumbers = 1 << 16;

    /// <summary>To be asked before anything goes through the numbers of a parameter.</summary>
    /// <exception cref="FormatException">It has too many.</exception>
    public static void CheckSize(TableEntry entry)
    {
        if (entry.Type.IsLargerThan(MaxNumbers))
        {
            throw new FormatException($"パラメーター「{entry.Name}」が大きすぎます。");
        }
    }

    /// <summary>After <see cref="CheckSize"/>.</summary>
    public static ConstantPlace Create(TableEntry entry, int first, int count, bool isInput)
    {
        var offsets = new List<int>();
        var register = 0;
        for (var i = 0; i < entry.Type.Elements; i++)
        {
            Add(entry.Type);
        }

        return new ConstantPlace(entry.Set, [.. offsets], isInput);

        void Add(TableType type)
        {
            foreach (var member in type.Members)
            {
                for (var i = 0; i < member.Elements; i++)
                {
                    Add(member);
                }
            }

            if (entry.Set != RegisterSet.Float)
            {
                // For other types D3DX itself fills the registers with numbers that belong elsewhere or to nobody.
                var isVector = type.Columns > 1;
                if (type.IsMatrix || type.Type == ConstantType.Struct || (isVector && (type.Elements > 1 || (entry.Set == RegisterSet.Int && count > 1))))
                {
                    throw Sm3Shader.Unsupported($"ベクトルの配列、行列、構造体など「{entry.Name}」の値をループの回数か分岐に使う書き方");
                }

                if (isVector && entry.Set == RegisterSet.Int)
                {
                    offsets.AddRange(Enumerable.Range(first * 4, type.Columns).Select(offset => count > 0 ? offset : -1));
                    return;
                }

                // Each number has a register of its own.
                for (var i = 0; i < type.Columns; i++, register++)
                {
                    offsets.Add(register < count ? (first + register) * 4 : -1);
                }

                return;
            }

            for (var row = 0; row < type.Rows; row++)
            {
                for (var column = 0; column < type.Columns; column++)
                {
                    var (own, component) = type.ColumnMajor ? (column, row) : (row, column);
                    offsets.Add(register + own < count ? ((first + register + own) * 4) + component : -1);
                }
            }

            register += type.Type == ConstantType.Struct ? 0 : type.ColumnMajor ? type.Columns : type.Rows;
        }
    }

    /// <summary>The type of every number of a parameter, in the order of the file.</summary>
    public static IEnumerable<ConstantType> Numbers(TableType type)
    {
        for (var i = 0; i < type.Elements; i++)
        {
            foreach (var number in type.Members.SelectMany(Numbers))
            {
                yield return number;
            }

            for (var k = 0; k < type.Rows * type.Columns; k++)
            {
                yield return type.Type;
            }
        }
    }
}
