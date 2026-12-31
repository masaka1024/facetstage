using System.Runtime.InteropServices;
using System.Text;

namespace FacetStage.Fx;

/// <summary>
/// A compiled Direct3D 9 effect ("fx_2_0") with one technique of one pass: its two shaders, and the values all
/// parameters have in the file. Everything is counted in 32-bit words.
/// </summary>
internal sealed class CompiledEffect
{
    private const uint Tag = 0xFEFF0901;
    private const uint VertexShaderState = 146;
    private const uint PixelShaderState = 147;
    private const int MaxDepth = FxStruct.MaxDepth + 1;

    private readonly uint[] _words;

    /// <summary>Offsets inside the file count from behind the two words at its start.</summary>
    private readonly int _end;

    private int _at;

    /// <exception cref="FormatException">The bytes are not such an effect.</exception>
    public CompiledEffect(byte[] bytes)
    {
        _words = MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
        if (bytes.Length % 4 != 0 || _words.Length < 6 || _words[0] != Tag || _words[1] % 4 != 0 || _words[1] / 4 > _words.Length - 6)
        {
            throw Damaged();
        }

        _end = _words.Length;
        _at = 2 + (int)(_words[1] / 4);
        var parameters = Count();
        var techniques = Count();
        Next();
        Count();
        for (var i = 0; i < parameters; i++)
        {
            ReadParameter();
        }

        if (techniques != 1)
        {
            throw Damaged();
        }

        Next();
        var annotations = Count();
        var passes = Count();
        Skip(annotations * 2);
        if (passes != 1)
        {
            throw Damaged();
        }

        Next();
        annotations = Count();
        var states = new uint[Count()];
        Skip(annotations * 2);
        for (var i = 0; i < states.Length; i++)
        {
            states[i] = Next();
            Skip(3);
        }

        var strings = Count();
        var resources = Count();
        for (var i = 0; i < strings; i++)
        {
            Next();
            Skip(Words(Next()));
        }

        for (var i = 0; i < resources; i++)
        {
            ReadResource(states);
        }
    }

    /// <summary>Shader bytecode without its size; empty when the pass has none.</summary>
    public uint[] VertexShader { get; private set; } = [];

    public uint[] PixelShader { get; private set; } = [];

    /// <summary>
    /// The values of the numeric parameters and structs as 32-bit numbers of their own types, in the order of the
    /// file: a matrix row by row, a struct member by member.
    /// </summary>
    public Dictionary<string, uint[]> Defaults { get; } = [];

    private static FormatException Damaged() => new("コンパイラーが作ったエフェクトを読めません。");

    private uint Next() => _at < _end ? _words[_at++] : throw Damaged();

    /// <summary>A number of things of which each takes at least one word.</summary>
    private int Count() => Next() is var count && count <= _end ? (int)count : throw Damaged();

    private int Words(uint bytes) => bytes <= (uint)_end * 4 ? (int)((bytes + 3) / 4) : throw Damaged();

    private void Skip(int words) => _at = words >= 0 && words <= _end - _at ? _at + words : throw Damaged();

    private void ReadParameter()
    {
        var type = Next();
        var value = Next();
        Next();
        Skip(Count() * 2);
        var at = Place(type);
        var name = Text(_words[Within(at + 2)]);
        var count = Numbers(ref at, 1);
        if (count > 0)
        {
            var start = Place(value);
            Defaults[name] = count <= _end - start ? _words[start..(start + count)] : throw Damaged();
        }
    }

    private int Within(int at) => at >= 0 && at < _end ? at : throw Damaged();

    private int Place(uint offset) => offset % 4 == 0 && offset / 4 < _end - 2 ? 2 + (int)(offset / 4) : throw Damaged();

    /// <summary>Moves behind the type at <paramref name="at"/>; the result is how many numbers its value has, 0 for textures and the like.</summary>
    private int Numbers(ref int at, int depth)
    {
        if (depth > MaxDepth)
        {
            throw Damaged();
        }

        var type = _words[Within(at)];
        var kind = _words[Within(at + 1)];
        var elements = Math.Max(1L, _words[Within(at + 4)]);
        at += 5;
        long one = 0;
        switch (kind)
        {
            case <= 3 when type is 1 or 2 or 3: // scalar, vector, matrix of bool, int or float
                var (first, second) = (_words[Within(at)], _words[Within(at + 1)]);

                // A vector is written as columns and rows, a matrix as rows and columns.
                one = (long)first * second;
                at += 2;
                break;
            case 5: // struct
                var members = _words[Within(at)];
                at++;
                for (var i = 0; i < members; i++)
                {
                    one += Numbers(ref at, depth + 1);
                }

                break;
        }

        return one * elements <= _end ? (int)(one * elements) : throw Damaged();
    }

    private string Text(uint offset)
    {
        var at = Place(offset);
        var bytes = MemoryMarshal.AsBytes(_words.AsSpan());
        var length = _words[at];
        return length > 0 && length <= bytes.Length - ((at + 1) * 4)
            ? Encoding.UTF8.GetString(bytes.Slice((at + 1) * 4, (int)length - 1))
            : throw Damaged();
    }

    private void ReadResource(uint[] states)
    {
        var technique = Next();
        Next();
        Next();
        var state = Next();
        var usage = Next();
        var words = Words(Next());
        var start = _at;
        Skip(words);
        if (technique != 0 || state >= states.Length || states[state] is not (VertexShaderState or PixelShaderState))
        {
            return;
        }

        if (usage != 0)
        {
            throw Damaged();
        }

        var shader = _words[start.._at];
        if (states[state] == VertexShaderState)
        {
            VertexShader = shader;
        }
        else
        {
            PixelShader = shader;
        }
    }
}
