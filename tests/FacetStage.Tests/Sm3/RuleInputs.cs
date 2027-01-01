using System.Runtime.InteropServices;

namespace FacetStage.Tests.Sm3;

/// <summary>
/// What Rules.fx and RulesAsm.fx are drawn with, on Direct3D 9 (tools\parity) and on DX12 (Sm3RuleTests). Both
/// compile this file.
/// </summary>
internal static class RuleInputs
{
    /// <summary>One draw into one pixel for each: x and y meet each other's special values, z and w are ordinary.</summary>
    public static readonly float[][] Values = [.. new (float X, float Y)[]
    {
        (0, 1), (1, 0), (0, 0), (-0f, 0), (2, 3), (-2, 0.5f), (0.5f, -2), (1e-30f, 1e-30f),
        (-1e-30f, 1), (1e-39f, 1), (1e20f, 1e20f), (-1e20f, 1e20f), (float.PositiveInfinity, 0), (0, float.PositiveInfinity), (float.NegativeInfinity, 0), (float.PositiveInfinity, 1),
        (float.PositiveInfinity, float.PositiveInfinity), (float.PositiveInfinity, float.NegativeInfinity), (float.NegativeInfinity, 2), (float.NaN, 0), (0, float.NaN), (float.NaN, 1), (1, float.NaN), (float.NaN, float.NaN),
        (2.5f, 3.5f), (-2.5f, -0.5f), (1000, 0.1f), (65504, 2), (4, -0f), (3, 3), (-7, 3), (1e-6f, 1e6f),
    }.Select((pair, i) => new[] { pair.X, pair.Y, new[] { 0.25f, -1, 0, 5 }[i % 4], new[] { 3, 0.5f, -2, 0, 1.5f }[i % 5] })];

    /// <summary>The texture "In": one row of A32B32G32R32F.</summary>
    public static byte[] Texture => MemoryMarshal.AsBytes<float>(Values.SelectMany(value => value).ToArray()).ToArray();

    /// <summary>A quad over the whole target as a strip of position, normal and texture coordinate; the vertices are not on the axes.</summary>
    public static readonly float[] Quad = [-1, 1, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 1, 0, -1, -1, 0, 0, 0, 0, 0, 1, 1, -1, 0, 0, 0, 0, 1, 1];

    /// <summary>All parameters by name, except those with a default in the file that is to be used.</summary>
    public static Dictionary<string, float[]> Parameters(int index) => new()
    {
        ["P"] = Values[index],
        ["Index"] = [index],
        ["Place"] = [(index + 0.5f) / Values.Length, 0.5f, 0, 0],
        ["Nought"] = [0],
        ["Table"] = [.. Enumerable.Range(0, 32).Select(i => (i * 0.37f) - 2)],
        ["Whole"] = [index % 8],
        ["Flag"] = [index % 2],
        ["Flags"] = [1, index % 3 == 0 ? 5 : 0, index % 4 == 1 ? 1 : 0],
        ["Square"] = [.. Enumerable.Range(1, 16).Select(i => i * 1.25f)],
        ["Rows"] = [.. Enumerable.Range(1, 16).Select(i => i * -0.5f)],
        ["Small"] = [.. Enumerable.Range(1, 12).Select(i => i * 3f)],
        ["Record"] = [101, 102, 103, 104, 105, 106, 107, 108, 109, 110, index % 2],
    };

    /// <summary>
    /// Operations of the part that D3DX computes on the CPU, with their numbers in the bytecode. HLSL cannot be
    /// made to use all of them, so the number is changed in a compiled effect. "Unary" uses exp2(P) and
    /// "Binary" P + P.yxwz.
    /// </summary>
    public static readonly (string Name, uint Code)[] Operations =
    [
        ("Mov", 0x100), ("Neg", 0x101), ("Rcp", 0x103), ("Frc", 0x104), ("Exp", 0x105), ("Log", 0x106), ("Rsq", 0x107), ("Sin", 0x108), ("Cos", 0x109),
        ("Asin", 0x10A), ("Acos", 0x10B), ("Atan", 0x10C), ("Min", 0x200), ("Max", 0x201), ("Lt", 0x202), ("Ge", 0x203), ("Add", 0x204), ("Mul", 0x205),
        ("Atan2", 0x206),
    ];

    /// <summary>
    /// What HLSL does not write, made by changing the code or the literals of a compiled effect. Indices: a parameter
    /// with a fraction read as a register number, other places in a table, literals with a fraction or beyond 32 bits.
    /// Last...: the last bits of functions that HLSL computes in another way itself, put in the place of exp2.
    /// Noise...: as HLSL writes them, only in D3DX there is nothing else that could compute them.
    /// </summary>
    public static readonly (string Name, string Code, uint[] From, uint[] To)[] Changes =
    [
        ("IndexFraction", "Table[Whole]", [1, 1, 2, 20, 2, 0], [1, 1, 2, 16, 2, 0]),
        ("IndexFractionOther", "Table[Whole]", [1, 1, 2, 20, 2, 0], [1, 1, 2, 17, 2, 0]),
        ("IndexFractionLiterals", "Lines[Whole]", [1, 1, 2, 4, 1, 8], [1, 1, 2, 0, 1, 8]),
        ("IndexFractionFirst", "Table[Order[Whole]]", [2, 20, 1, 24, 2, 0], [2, 16, 1, 24, 2, 0]),
        ("IndexFractionSecond", "Table[Order[Whole]]", [2, 20, 1, 24, 2, 0], [1, 24, 2, 16, 2, 0]),
        ("IndexFractionComputed", "Table[P.x * 0.37]", [1, 1, 7, 4, 2, 0], [1, 1, 7, 0, 2, 0]),
        ("IndexTableUp", "Table[Order[Whole]]", [0, 0x40080000], [0, 0x3FFC0000]),
        ("IndexTableDown", "Table[Order[Whole]]", [0, 0x40080000], [0, 0xBFFC0000]),
        ("IndexTableTie", "Table[Order[Whole]]", [0, 0x40080000], [0, 0x400C0000]),
        ("IndexTableBig", "Lines[Order[Whole]]", [0, 0x40080000], [0x20600000, 0x41E00000]),
        ("IndexTableBigDown", "Lines[Order[Whole]]", [0, 0x40080000], [0x20600000, 0xC1E00000]),
        ("IndexTableBigger", "Lines[Order[Whole]]", [0, 0x40080000], [0x00100000, 0x41F00000]),
        ("IndexTableOutside", "Lines[Order[Whole]]", [0, 0x40080000], [0, 0x43E00000]),
        ("IndexTableEndless", "Lines[Order[Whole]]", [0, 0x40080000], [0, 0x7FF00000]),
        ("IndexTableNoNumber", "Lines[Order[Whole]]", [0, 0x40080000], [0, 0x7FF80000]),
        ("LastSin", "frac(exp2(Index * 0.1484375) * 35184372088832.0)", [0x10500001], [0x10800001]),
        ("LastCos", "frac(exp2(Index * 6.046875) * 35184372088832.0)", [0x10500001], [0x10900001]),
        ("LastAsin", "frac(exp2(Index * 0.01971435546875) * 35184372088832.0)", [0x10500001], [0x10A00001]),
        ("LastAcos", "frac(exp2(Index * 0.026462554931640625) * 35184372088832.0)", [0x10500001], [0x10B00001]),
        ("LastAtan", "frac(exp2(Index * 0.0234375) * 35184372088832.0)", [0x10500001], [0x10C00001]),
        ("Noise", "noise(P.x)", [0x50200001], [0x50200001]),
        ("Noise2", "noise(P.xy)", [0x50200002], [0x50200002]),
        ("Noise3", "noise(P.xyz)", [0x50200003], [0x50200003]),
        ("Noise4", "noise(P)", [0x50200004], [0x50200004]),
        ("NoiseOrdinary", "noise(float3(Index * 1.375 - 9, Index * 0.6875, Index * -2.125))", [0x50200003], [0x50200003]),
        ("NoiseFar", "noise(float2(Index * 977.25, Index * -641.875))", [0x50200002], [0x50200002]),
        ("NoiseCell", "noise(float3(Index * 9 + 0.5, Index * 17 + 0.25, Index * 5 + 0.75))", [0x50200003], [0x50200003]),
        ("NoiseIntoOther", "noise(noise(Index * 0.375) * 9 + 0.125)", [0x50200001], [0x50200001]),
    ];

    private const uint CodeTag = 0x434C5846;
    private const int OperationBits = 20;

    public static string OperationSource(uint code) =>
        "float4 P; float4 V(float4 p : POSITION) : POSITION { return p; } float4 F() : COLOR { return " + (code < 0x200 ? "exp2(P)" : "P + P.yxwz")
        + "; } technique T { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 V(); PixelShader = compile ps_3_0 F(); } }";

    /// <param name="code">What is read, with an entry of <see cref="Changes"/>. The parameters: Table at 0, P at 16, Whole at 20.</param>
    public static string ChangeSource(string code) =>
        "float4 P; float4 Table[4]; int Whole; float Index; static const int Order[4] = { 2, 0, 3, 1 }; static const float4 Lines[3] = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };"
        + "void V(float4 p : POSITION, out float4 o : POSITION, out float4 r : TEXCOORD0, out float4 s : TEXCOORD1) { o = p; s = P * 2; r = " + code + "; } float4 F(float4 r : TEXCOORD0) : COLOR { return r; }"
        + "technique T { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 V(); PixelShader = compile ps_3_0 F(); } }";

    /// <summary>Changes these words, wherever they are, to as many others.</summary>
    public static byte[] Patch(byte[] effect, uint[] from, uint[] to)
    {
        var words = MemoryMarshal.Cast<byte, uint>(effect).ToArray();
        var changed = 0;
        for (var i = 0; i + from.Length <= words.Length; i++)
        {
            if (words.AsSpan(i, from.Length).SequenceEqual(from))
            {
                to.CopyTo(words, i);
                changed++;
            }
        }

        return changed > 0 ? MemoryMarshal.AsBytes(words.AsSpan()).ToArray() : throw new InvalidOperationException("The words were not found.");
    }

    /// <summary>The effect of a rule of <see cref="Operations"/> or <see cref="Changes"/>.</summary>
    /// <param name="compile">Makes the code of an effect from its text.</param>
    public static byte[] CpuRule(string name, Func<string, byte[]> compile)
    {
        foreach (var change in Changes)
        {
            if (change.Name == name)
            {
                return Patch(compile(ChangeSource(change.Code)), change.From, change.To);
            }
        }

        var code = Array.Find(Operations, operation => operation.Name == name).Code;
        return Patch(compile(OperationSource(code)), code);
    }

    /// <summary>Changes exp or add to another operation in the effect made from <see cref="OperationSource"/>.</summary>
    public static byte[] Patch(byte[] effect, uint code)
    {
        var words = MemoryMarshal.Cast<byte, uint>(effect).ToArray();
        var at = Array.IndexOf(words, CodeTag) + 1;
        var from = code < 0x200 ? 0x105u : 0x204u;
        var changed = 0;
        for (var i = at + 1; i < words.Length; i++)
        {
            // An operation with its number of arguments behind it.
            if ((words[i] >> OperationBits & 0x7FF) == from && words[i + 1] is 1 or 2)
            {
                words[i] = (words[i] & ~(0x7FFu << OperationBits)) | (code << OperationBits);
                changed++;
            }
        }

        return changed is > 0 and <= 4 ? MemoryMarshal.AsBytes(words.AsSpan()).ToArray() : throw new InvalidOperationException($"{changed} operations found.");
    }
}
