using System.Text;

namespace FacetStage.Fx;

/// <summary>
/// Writes a shader of Direct3D 9 again as HLSL for shader model 5, instruction by instruction, so that it computes
/// the same numbers. How each instruction treats 0, negative numbers, infinity and NaN is what Microsoft's
/// Direct3D 9 was measured to do; the measurements are the rules in tests\FacetStage.Tests\Sm3. The result needs
/// the strict mode of the compiler: without it NaN is assumed never to occur.
/// A driver of DX12 was seen to regroup sums and products all the same, also those marked "precise": x - x is 0 for
/// it when x is infinite, and (x - 0.3) + 0.3 is x. Hiding a factor 1 from it in every sum would help, but costs time.
/// </summary>
internal sealed class Sm3Writer
{
    public const string EntryPoint = "Main";

    private const string Components = "xyzw";

    /// <summary>Stands before every loop; see <see cref="Source"/>.</summary>
    private const string Start = "START";

    private const int MaxInputs = 16;
    private const int MaxColors = 4;

    /// <summary>For ifc, breakc and setp, by their control number.</summary>
    private static readonly string[] Comparisons = ["", ">", "==", ">=", "<", "!=", "<="];

    /// <summary>
    /// Z: a factor, or 0 when the other factor is 0. The abs in its test looks needless, but without it a driver of
    /// DX12 was seen to give NaN for 0 times infinity when the 0 got a sign earlier, even in another register or
    /// before a branch. LOG gives the smallest finite number for 0, and like RSQ ignores
    /// the sign. MN and MX: for single numbers the compiler makes a comparison of min and max, which can give the
    /// NaN; a whole vector stays the instruction, which gives the other number. NRM is what nrm multiplies with in a
    /// pixel shader: always finite, also for NaN. In a vertex shader it is just 1 / sqrt. HIDE: a itself, which the
    /// compiler does not find out. POS: 0 for a negative
    /// number and for NaN. It and ABS work on integers, because what the compiler concludes about numbers forgets NaN. RCP: with
    /// the same infinity for -0 as for 0.
    /// </summary>
    private const string Functions = """
        #define FM 3.402823466e38
        float Z(float a, float b) { return abs(b) == 0 ? 0 : a; }
        float2 Z(float2 a, float2 b) { return abs(b) == 0 ? 0 : a; }
        float3 Z(float3 a, float3 b) { return abs(b) == 0 ? 0 : a; }
        float4 Z(float4 a, float4 b) { return abs(b) == 0 ? 0 : a; }
        float ABS(float a) { return asfloat(asuint(a) & 0x7FFFFFFF); }
        float2 ABS(float2 a) { return asfloat(asuint(a) & 0x7FFFFFFF); }
        float3 ABS(float3 a) { return asfloat(asuint(a) & 0x7FFFFFFF); }
        float4 ABS(float4 a) { return asfloat(asuint(a) & 0x7FFFFFFF); }
        float POS(float a) { return asuint(a) > 0x7F800000 ? 0 : a; }
        float2 POS(float2 a) { return asuint(a) > 0x7F800000 ? 0 : a; }
        float3 POS(float3 a) { return asuint(a) > 0x7F800000 ? 0 : a; }
        float4 POS(float4 a) { return asuint(a) > 0x7F800000 ? 0 : a; }
        float RCP(float a) { return a == 0 ? asfloat(0x7F800000) : rcp(a); }
        float LOG(float a) { return abs(a) < 1.17549435e-38 ? -FM : log2(abs(a)); }
        float RSQ(float a) { return rsqrt(abs(a)); }
        float4 MN(float4 a, float4 b) { return min(a, b); }
        float4 MX(float4 a, float4 b) { return max(a, b); }
        float NRM(float3 a) { return MN(MX(RSQ(dot(a, a)).xxxx, -FM), FM).x; }
        float4 HIDE(float4 a, uint any) { return asfloat(asuint(a) ^ any * (any * (any + 1) & 1)); }

        """;

    private readonly Sm3Shader _shader;
    private readonly ShaderLink _link;
    private readonly ZeroRule _zeros;
    private readonly StringBuilder _body = new();
    private readonly Dictionary<int, float[]> _literals = [];
    private readonly Dictionary<int, int[]> _wholeLiterals = [];
    private readonly Stack<string> _loops = new();
    private readonly Stack<string> _turns = new(); // the counters of all open loops
    private readonly SortedSet<int> _colors = [];
    private string _absolute = "abs";
    private int _indent = 1;
    private int _names;
    private int _temps;
    private int _predicates;
    private bool _address;
    private bool _depth;
    private bool _relativeInput;
    private bool _relativeOutput;

    /// <param name="wildInputs">What of its inputs may be infinite or NaN: the <see cref="WildOutputs"/> of the vertex shader before it.</param>
    /// <param name="floats">Float registers that have to exist beyond those the code names: of parameters and the CPU part.</param>
    /// <exception cref="FormatException">The shader has something this translation does not know.</exception>
    public Sm3Writer(Sm3Shader shader, ShaderLink link, IReadOnlySet<(Semantic Semantic, int Component)> wildInputs, int floats, int bools)
    {
        _shader = shader;
        _link = link;
        FloatRegisters = floats;
        BoolRegisters = bools;
        foreach (var instruction in shader.Code)
        {
            Collect(instruction);
        }

        _zeros = new ZeroRule(shader, _literals, Declared(Sm3Register.Input)
            .SelectMany(input => Lanes(input.Destination!.Lanes).Where(component => wildInputs.Contains((Semantic.Of(input), component))).Select(component => (input.Destination!.Number * 4) + component))
            .ToHashSet());
        if (HasRelativeConstants)
        {
            // Everything in a register can be reached by number.
            FloatRegisters = shader.Table.Where(entry => entry.Set == RegisterSet.Float).Select(entry => entry.Register + entry.Count)
                .Concat(_literals.Keys.Select(register => register + 1)).Append(1).Append(FloatRegisters).Max();
        }

        foreach (var instruction in shader.Code)
        {
            Write(instruction);
        }
    }

    /// <summary>float4 numbers at the start of the constant buffer; the whole and then the bool registers follow, 16 bytes each.</summary>
    public int FloatRegisters { get; private set; }

    public int IntRegisters { get; private set; }

    public int BoolRegisters { get; private set; }

    /// <summary>Whether the values of "def" must be in the constant buffer too.</summary>
    public bool HasRelativeConstants { get; private set; }

    public IReadOnlyDictionary<int, float[]> Literals => _literals;

    /// <summary>The kinds of the textures by register, in order.</summary>
    public SortedDictionary<int, TextureKind> Samplers { get; } = [];

    /// <summary>What a vertex shader hands on that may be infinite or NaN.</summary>
    public HashSet<(Semantic Semantic, int Component)> WildOutputs =>
    [
        .. Declared(Sm3Register.Output).Select(output => (Register: output.Destination!, Semantic: Semantic.Of(output)))
            .Where(output => !(_link.ClampsColors && ShaderLink.IsColor(output.Semantic)))
            .SelectMany(output => Lanes(output.Register.Lanes).Where(component => _zeros.IsWildOutput(output.Register.Number, component)).Select(component => (output.Semantic, component))),
    ];

    /// <param name="hidesStart">
    /// Hides from the compiler what the registers contain when a loop starts. It gives up ("can't unroll loops marked
    /// with loop attribute", or an internal error) when a register starts with a literal, is changed only by literals
    /// and decides about something in the loop that can also be left early. As this may cost time on the GPU, it is
    /// for a second attempt.
    /// </param>
    public string Source(string? alphaTest, bool hidesStart = false)
    {
        var text = new StringBuilder(Functions);
        if (_body.ToString().Contains(Start))
        {
            text.Append($"#define {Start}{(hidesStart && Unknown is { } unknown ? string.Concat(Enumerable.Range(0, _temps).Select(number => $" r{number} = HIDE(r{number}, asuint({unknown}.x));")) : "")}\n");
        }

        if (FloatRegisters + IntRegisters + BoolRegisters > 0)
        {
            text.Append($"cbuffer Constants : register(b{PassBridge.ConstantRegister}) {{ {Array("float4 c", FloatRegisters)}{Array("int4 i", IntRegisters)}{Array("uint4 b", BoolRegisters)}}};\n");
        }

        if (HasRelativeConstants)
        {
            // Outside of the registers Direct3D 9 reads 0. DX12 reads whatever is there, and stops the GPU when nothing is.
            text.Append($"float4 C(int n) {{ return (uint)n < {FloatRegisters} ? c[min((uint)n, {FloatRegisters - 1})] : 0; }}\n");
        }

        foreach (var (register, kind) in Samplers)
        {
            var type = kind switch { TextureKind.Cube => "TextureCube", TextureKind.Volume => "Texture3D", _ => "Texture2D" };
            text.Append($"{type}<float4> t{register} : register(t{register}); SamplerState s{register} : register(s{register});\n");
        }

        foreach (var (register, numbers) in _literals)
        {
            // As bits: text could lose the last of them.
            text.Append($"static const float4 k{register} = asfloat(uint4({string.Join(", ", numbers.Select(number => $"0x{BitConverter.SingleToUInt32Bits(number):x}u"))}));\n");
        }

        foreach (var (register, numbers) in _wholeLiterals)
        {
            text.Append($"static const int4 ki{register} = int4({string.Join(", ", numbers)});\n");
        }

        text.Append(_link.Varyings);
        return (_shader.IsPixel ? WritePixel(text, alphaTest) : WriteVertex(text)).ToString();

        static string Array(string name, int length) => length == 0 ? "" : $"{name}[{length}]; ";
    }

    /// <summary>Something the compiler cannot know, if there is any.</summary>
    private string? Unknown => _shader.IsPixel ? "input.p"
        : Declared(Sm3Register.Input).FirstOrDefault() is { } input ? $"{(_relativeInput ? "a" : "v")}{input.Destination!.Number}" : null;

    private static string Named(int lanes) => string.Concat(Lanes(lanes).Select(component => Components[component]));

    private static IEnumerable<int> Lanes(int lanes) => Enumerable.Range(0, 4).Where(component => (lanes >> component & 1) != 0);

    private IEnumerable<Sm3Instruction> Declared(Sm3Register register) =>
        _shader.Code.Where(instruction => instruction.Op == Sm3Op.Dcl && instruction.Destination!.Register == register);

    /// <summary>Notes which registers there are, and refuses those that cannot be used as they are.</summary>
    private void Collect(Sm3Instruction instruction)
    {
        var destination = instruction.Destination;
        switch (instruction.Op)
        {
            case Sm3Op.Def when destination!.Register == Sm3Register.Constant:
                _literals[destination.Number] = [.. instruction.Words.Select(BitConverter.UInt32BitsToSingle)];
                return;
            case Sm3Op.DefI when destination!.Register == Sm3Register.Int:
                _wholeLiterals[destination.Number] = [.. instruction.Words.Select(word => (int)word)];
                return;
            case Sm3Op.Dcl when destination!.Register == Sm3Register.Sampler:
                Samplers[destination.Number] = (instruction.Words[0] >> 27 & 15) switch
                {
                    2 => TextureKind.Texture2D,
                    3 => TextureKind.Cube,
                    4 => TextureKind.Volume,
                    var kind => throw Sm3Shader.Unsupported($"サンプラーの種類 {kind} "),
                };
                return;
        }

        foreach (var operand in instruction.Sources.Append(destination).Append(instruction.Predicate).OfType<Sm3Operand>())
        {
            Collect(operand, instruction, ReferenceEquals(operand, destination));
        }
    }

    private void Collect(Sm3Operand operand, Sm3Instruction instruction, bool isDestination)
    {
        switch (operand.Register)
        {
            case Sm3Register.Temp when operand.Relative is null:
                _temps = Math.Max(_temps, operand.Number + 1);
                break;
            case Sm3Register.Input when !isDestination || instruction.Op is Sm3Op.Dcl or Sm3Op.TexKill:
                _relativeInput |= operand.Relative is not null;
                break;
            case Sm3Register.Constant when !isDestination && operand.Relative is not null:
                HasRelativeConstants = true;
                break;
            case Sm3Register.Constant when !isDestination:
                if (!_literals.ContainsKey(operand.Number))
                {
                    FloatRegisters = Math.Max(FloatRegisters, operand.Number + 1);
                }

                break;
            case Sm3Register.Address when isDestination && !_shader.IsPixel:
                _address = true;
                break;
            case Sm3Register.Output when isDestination && !_shader.IsPixel:
                _relativeOutput |= operand.Relative is not null;
                break;
            case Sm3Register.Int when !isDestination && operand.Relative is null:
                if (!_wholeLiterals.ContainsKey(operand.Number))
                {
                    IntRegisters = Math.Max(IntRegisters, operand.Number + 1);
                }

                break;
            case Sm3Register.Bool when !isDestination && operand.Relative is null:
                BoolRegisters = Math.Max(BoolRegisters, operand.Number + 1);
                break;
            case Sm3Register.Color when isDestination && _shader.IsPixel && operand is { Relative: null, Number: < MaxColors }:
                _colors.Add(operand.Number);
                break;
            case Sm3Register.Depth when isDestination && _shader.IsPixel && operand.Relative is null:
                _depth = true;
                break;
            case Sm3Register.Sampler when !isDestination && operand.Relative is null && instruction.Op is (Sm3Op.TexLd or Sm3Op.TexLdd or Sm3Op.TexLdl):
                break;
            case Sm3Register.Loop when instruction.Op == Sm3Op.Loop && !isDestination:
                break;
            case Sm3Register.Misc when _shader.IsPixel && operand is { Relative: null, Number: 0 or 1 } && (!isDestination || instruction.Op == Sm3Op.Dcl):
                break;
            case Sm3Register.Predicate when operand is { Relative: null } && (!isDestination || instruction.Op == Sm3Op.SetP):
                _predicates = Math.Max(_predicates, operand.Number + 1);
                break;
            default:
                throw Sm3Shader.Unsupported($"シェーダーのこの使い方（命令 {instruction.Op.ToString().ToLowerInvariant()}、レジスター {operand.Register.ToString().ToLowerInvariant()}{operand.Number}）");
        }
    }

    private StringBuilder WriteVertex(StringBuilder text)
    {
        var arguments = new List<string>();
        var before = new StringBuilder(Registers());
        var after = new StringBuilder();
        var hasPosition = false;
        if (_relativeInput)
        {
            before.Append($"  float4 vs[{MaxInputs}] = (float4[{MaxInputs}])0;\n");
        }

        foreach (var declaration in Declared(Sm3Register.Input))
        {
            // Vertex data arrives as float, whatever the function wanted.
            var number = declaration.Destination!.Number;
            var (name, semantic) = ($"{(_relativeInput ? "a" : "v")}{number}", Semantic.Of(declaration));
            if (semantic == Semantic.VertexNumber)
            {
                // All draws have indices, so this is the place of the vertex among those of the model.
                arguments.Add("uint vertex : SV_VertexID");
                before.Append($"  float4 {name} = float4(vertex, 0, 0, 1);\n");
            }
            else
            {
                arguments.Add($"float4 {name} : {semantic}");
            }

            if (_relativeInput)
            {
                before.Append($"  vs[{number}] = a{number};\n");
            }
        }

        if (_relativeOutput)
        {
            before.Append($"  float4 os[{MaxInputs}] = (float4[{MaxInputs}])0;\n");
        }
        else
        {
            foreach (var number in Declared(Sm3Register.Output).Select(declaration => declaration.Destination!.Number).Distinct())
            {
                before.Append($"  float4 o{number} = 0;\n");
            }
        }

        foreach (var declaration in Declared(Sm3Register.Output))
        {
            var semantic = Semantic.Of(declaration);
            hasPosition |= semantic.IsPosition;
            if (_link.Output(semantic) is { } field)
            {
                var lanes = Named(declaration.Destination!.Lanes);
                var value = $"{Register(declaration.Destination)}.{lanes}";
                after.Append($"  output.{field}.{lanes} = {(_link.ClampsColors && ShaderLink.IsColor(semantic) ? $"saturate({value})" : value)};\n");
            }
        }

        if (!hasPosition)
        {
            throw new FormatException("頂点シェーダーがPOSITIONを出力していません。");
        }

        return text.Append($"Varyings {EntryPoint}({string.Join(", ", arguments)})\n{{\n  Varyings output = (Varyings)0;\n").Append(before).Append(_body).Append(after).Append("  return output;\n}\n");
    }

    private StringBuilder WritePixel(StringBuilder text, string? alphaTest)
    {
        // The compiler refuses such shaders itself; the alpha test relies on it.
        if (!_colors.Contains(0) || _colors.Max != _colors.Count - 1)
        {
            throw new FormatException("ピクセルシェーダーの出力は、COLOR0から順に続いている必要があります。");
        }

        text.Append(alphaTest).Append("struct Targets {");
        foreach (var color in _colors)
        {
            text.Append($" float4 c{color} : SV_Target{color};");
        }

        text.Append(_depth ? " float d : SV_Depth;" : "").Append(" };\n");
        var usesFace = Declared(Sm3Register.Misc).Any(declaration => declaration.Destination!.Number == 1);
        text.Append($"Targets {EntryPoint}(Varyings input{(usesFace ? ", bool front : SV_IsFrontFace" : "")})\n{{\n").Append(Registers());
        if (_relativeInput)
        {
            text.Append($"  float4 vs[{MaxInputs}] = (float4[{MaxInputs}])0;\n");
        }
        else
        {
            foreach (var number in Declared(Sm3Register.Input).Select(declaration => declaration.Destination!.Number).Distinct())
            {
                text.Append($"  float4 v{number} = 0;\n");
            }
        }

        foreach (var declaration in Declared(Sm3Register.Input))
        {
            var lanes = Named(declaration.Destination!.Lanes);
            text.Append($"  {Register(declaration.Destination)}.{lanes} = input.{_link.Input(Semantic.Of(declaration))}.{lanes};\n");
        }

        // The place of a pixel is a whole number in Direct3D 9.
        text.Append("  float4 vPos = float4(input.p.xy - 0.5, input.p.zw);\n");
        text.Append(usesFace ? "  float4 vFace = front ? 1 : -1;\n" : "");
        foreach (var color in _colors)
        {
            text.Append($"  float4 oC{color} = 0;\n");
        }

        text.Append(_depth ? "  float4 oDepth = 0;\n" : "").Append(_body).Append("  Targets output;\n");
        foreach (var color in _colors)
        {
            text.Append($"  output.c{color} = oC{color};\n");
        }

        text.Append(_depth ? "  output.d = oDepth.x;\n" : "");
        return text.Append(alphaTest is null ? "" : $"  if (!{PassBridge.AlphaTestFunction}(oC0.w)) discard;\n").Append("  return output;\n}\n");
    }

    private string Registers() =>
        string.Concat(Enumerable.Range(0, _temps).Select(number => $"  float4 r{number} = 0;\n"))
        + string.Concat(Enumerable.Range(0, _predicates).Select(number => $"  bool4 p{number} = false;\n"))
        + (_address ? "  int4 a0 = 0;\n" : "");

    private string Register(Sm3Operand operand)
    {
        var number = operand.Number;
        return operand.Register switch
        {
            Sm3Register.Temp => $"r{number}",
            Sm3Register.Input when _relativeInput => $"vs[{Index(operand, MaxInputs)}]",
            Sm3Register.Input => $"v{number}",
            Sm3Register.Constant when operand.Relative is not null => $"C({Index(operand, null)})",
            Sm3Register.Constant => _literals.ContainsKey(number) ? $"k{number}" : $"c[{number}]",
            Sm3Register.Address => "a0",
            Sm3Register.Output when _relativeOutput => $"os[{Index(operand, MaxInputs)}]",
            Sm3Register.Output => $"o{number}",
            Sm3Register.Int => _wholeLiterals.ContainsKey(number) ? $"ki{number}" : $"i[{number}]",
            Sm3Register.Color => $"oC{number}",
            Sm3Register.Depth => "oDepth",
            Sm3Register.Bool => $"(b[{number}].xxxx != 0)",
            Sm3Register.Misc => number == 0 ? "vPos" : "vFace",
            _ => $"p{number}",
        };
    }

    /// <param name="size">Of a local array, which must not be left; null for the constants, whose function sees to it.</param>
    private string Index(Sm3Operand operand, int? size)
    {
        if (operand.Relative is null)
        {
            return $"{operand.Number}";
        }

        var register = operand.Relative.Register == Sm3Register.Loop
            ? _loops.TryPeek(out var loop) ? loop : throw Sm3Shader.Unsupported("ループの外でのaL")
            : $"a0.{Components[operand.Relative.Component(0)]}";
        var sum = $"{register} + {operand.Number}";
        return size is null ? sum : $"clamp({sum}, 0, {size - 1})";
    }

    /// <summary>The components of a source that belong to these places.</summary>
    private string Source(Sm3Operand source, IEnumerable<int> places)
    {
        var value = $"{Register(source)}.{string.Concat(places.Select(place => Components[source.Component(place)]))}";
        return source.Modifier switch
        {
            Sm3Modifier.Negate => $"-{value}",
            Sm3Modifier.Absolute => $"{_absolute}({value})",
            Sm3Modifier.NegativeAbsolute => $"-{_absolute}({value})",
            Sm3Modifier.Not => $"!{value}",
            _ => value,
        };
    }

    private string Source(Sm3Operand source, int count) => Source(source, Enumerable.Range(0, count));

    private void Line(string text) => _body.Append(' ', _indent * 2).Append(text).Append('\n');

    private void Open(string text)
    {
        Line(text);
        _indent++;
    }

    private void Close(string text)
    {
        _indent--;
        Line(text);
    }

    /// <summary>A factor at these places, and 0 where the other one is 0 if the guard asks for it.</summary>
    /// <remarks>
    /// The sign stands outside and the test is without one. Inside, a driver of DX12 was seen to give NaN for
    /// 0 times infinity all the same, where the software renderer of Windows follows the shader.
    /// </remarks>
    private string Guarded(Sm3Operand factor, Sm3Operand other, int[] places, int guard)
    {
        var (plain, sign) = WithoutSign(factor);
        var tested = other with { Modifier = Sm3Modifier.None };
        var guarded = places.Where(place => (guard >> place & 1) != 0).ToArray();
        return guarded.Length == 0 ? Source(factor, places)
            : guarded.Length == places.Length ? Guard(places)
            : $"float{places.Length}({string.Join(", ", places.Select(place => guarded.Contains(place) ? Guard([place]) : Source(factor, [place])))})";

        string Guard(int[] some) => $"{sign}Z({Source(plain, some)}, {Source(tested, some)})";
    }

    /// <summary>The comparison of ifc, breakc and setp.</summary>
    /// <remarks>
    /// "== 0" and "!= 0" compare the number with its own negative, as Microsoft's compiler does as well: AMD's driver
    /// (32.0.32031.5009) finds the negative of a constant or of an absolute value that is 0 different from the literal 0.
    /// The answer is the same for both zeros, for infinity and for NaN.
    /// </remarks>
    private string Comparison(Sm3Instruction instruction, int[] places)
    {
        var (left, right) = (instruction.Sources[0], instruction.Sources[1]);
        var sign = Comparisons[instruction.Control];
        if (sign is "==" or "!=")
        {
            var (number, literal) = places.Any(place => IsZero(right, place)) ? (left, right) : (right, left);
            if (places.Any(place => IsZero(literal, place)))
            {
                var plain = number with { Modifier = Sm3Modifier.None };
                return places.All(place => IsZero(literal, place))
                    ? $"{Source(plain, places)} {sign} -{Source(plain, places)}"
                    : $"{List(places, place => Source(IsZero(literal, place) ? plain : number, [place]))} {sign} {List(places, place => IsZero(literal, place) ? $"-{Source(plain, [place])}" : Source(literal, [place]))}";
            }
        }

        return sign switch
        {
            ">=" => NotLess(left, right, places),
            "<=" when left.Register == Sm3Register.Constant => NotLess(right, left, places),
            _ => $"{Source(left, places)} {sign} {Source(right, places)}",
        };
    }

    /// <summary>a &gt;= 0, written as a &gt;= -a, which is the same for all numbers and for NaN.</summary>
    /// <remarks>
    /// Microsoft's compiler (both versions) takes "(a >= 0 ? y : -1) >= 0" for "a >= 0" if it knows that a is never
    /// above 0, such as saturate(x) - 1 or min(x, 0): y is then lost. And of "a >= 0 ? 0 : a" it makes min(a, 0),
    /// which loses NaN, also when the last a is a copy in another register.
    /// </remarks>
    private string NotBelowZero(Sm3Operand source, int[] places) => $"{Source(source, places)} >= {Source(Negative(source), places)}";

    /// <summary>left &gt;= right, for other limits than 0 written as -left &lt;= -right; see <see cref="NotBelowZero"/>.</summary>
    private string NotLess(Sm3Operand left, Sm3Operand right, int[] places)
    {
        return places.All(place => IsZero(right, place)) ? NotBelowZero(left, places)
            : places.All(place => IsZero(left, place)) ? NotBelowZero(Negative(right), places)
            : $"{Turned(left)} <= {Turned(right)}";

        // The literal 0 stays 0: with -0 the compiler was seen to leave the comparison out.
        string Turned(Sm3Operand source) =>
            places.Any(place => IsZero(source, place)) ? List(places, place => IsZero(source, place) ? "0" : Source(Negative(source), [place]))
            : Source(Negative(source), places);
    }

    private static string List(int[] places, Func<int, string> one) => $"float{places.Length}({string.Join(", ", places.Select(one))})";

    /// <summary>Whether it is the literal 0 there.</summary>
    private bool IsZero(Sm3Operand source, int place) =>
        source is { Register: Sm3Register.Constant, Relative: null } && _literals.TryGetValue(source.Number, out var numbers) && numbers[source.Component(place)] == 0;

    private static Sm3Operand Negative(Sm3Operand source) => source with
    {
        Modifier = source.Modifier switch
        {
            Sm3Modifier.None => Sm3Modifier.Negate,
            Sm3Modifier.Negate => Sm3Modifier.None,
            Sm3Modifier.Absolute => Sm3Modifier.NegativeAbsolute,
            Sm3Modifier.NegativeAbsolute => Sm3Modifier.Absolute,
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        },
    };

    private static (Sm3Operand Number, string Sign) WithoutSign(Sm3Operand source) => source.Modifier switch
    {
        Sm3Modifier.Negate => (source with { Modifier = Sm3Modifier.None }, "-"),
        Sm3Modifier.NegativeAbsolute => (source with { Modifier = Sm3Modifier.Absolute }, "-"),
        _ => (source, ""),
    };

    private (string First, string Second) Factors(Sm3Operand first, Sm3Operand second, int[] places, ZeroGuard guard) =>
        (Guarded(first, second, places, guard.First), Guarded(second, first, places, guard.Second));

    /// <summary>These places of a source as a factor.</summary>
    private Factor Take(Sm3Operand source, IEnumerable<int> places)
    {
        var (plain, sign) = WithoutSign(source);
        return new Factor(Source(plain, places), sign);
    }

    /// <summary>For factors that are guarded as a whole or not at all.</summary>
    private static string Product(Factor first, Factor second, ZeroGuard guard) =>
        $"({first.Guarded(second, guard.First != 0)} * {second.Guarded(first, guard.Second != 0)})";

    /// <summary>A factor and, apart from it, its sign, which must stay outside of a guard; see <see cref="Guarded"/>.</summary>
    /// <param name="Number">Without a sign in front.</param>
    private readonly record struct Factor(string Number, string Sign = "")
    {
        public string Guarded(Factor other, bool isGuarded) => isGuarded ? $"{Sign}Z({Number}, {other.Number})" : Sign + Number;
    }

    private void Write(Sm3Instruction instruction)
    {
        var sources = instruction.Sources;
        var lanes = instruction.Destination is { } destination ? Lanes(destination.Lanes).ToArray() : [];
        var written = Named(instruction.Destination?.Lanes ?? 0);
        var guard = _zeros.Of(instruction);
        _absolute = _zeros.NeedsCarefulAbsolute(instruction) ? "ABS" : "abs";
        switch (instruction.Op)
        {
            case Sm3Op.Dcl or Sm3Op.Def or Sm3Op.DefI or Sm3Op.Nop:
                break;
            case Sm3Op.Mov:
                Set(Each(0));
                break;
            case Sm3Op.Mova:
                Set($"(int{lanes.Length})floor({Each(0)} + 0.5)");
                break;
            case Sm3Op.Add:
                Set($"{Each(0)} + {Each(1)}");
                break;
            case Sm3Op.Sub:
                Set($"{Each(0)} - {Each(1)}");
                break;
            case Sm3Op.Mul:
                var (left, right) = Factors(sources[0], sources[1], lanes, guard);
                Set($"({left} * {right})");
                break;
            case Sm3Op.Mad:
                var (first, second) = Factors(sources[0], sources[1], lanes, guard);
                Set($"mad({first}, {second}, {Each(2)})");
                break;
            case Sm3Op.Lrp:
                Set($"{Product(Take(sources[0], lanes), new Factor($"({Each(1)} - {Each(2)})"), guard)} + {Each(2)}");
                break;
            case Sm3Op.Dp2Add:
                // Measured with numbers that cancel: the second product first.
                var (a0, b0) = Factors(sources[0], sources[1], [0], guard);
                var (a1, b1) = Factors(sources[0], sources[1], [1], guard);
                Set($"mad({a0}, {b0}, mad({a1}, {b1}, {Single(2)}))");
                break;
            case Sm3Op.Dp3:
                Set(LongDot(3));
                break;
            case Sm3Op.Dp4:
                Set(LongDot(4));
                break;
            case Sm3Op.Crs:
                int[] next = [1, 2, 0], last = [2, 0, 1];
                Set($"({Product(Take(sources[0], next), Take(sources[1], last), guard)} - {Product(Take(sources[0], last), Take(sources[1], next), guard)}).{written}");
                break;
            case Sm3Op.Nrm:
                Line("{");
                var vector = Source(sources[0], 3);
                Line($"  float factor = {(_shader.IsPixel ? $"NRM({vector})" : $"RSQ(dot({vector}, {vector}))")};");
                Set($"{Product(Take(sources[0], Enumerable.Range(0, 4)), new Factor("factor.xxxx"), guard)}.{written}");
                Line("}");
                break;
            case Sm3Op.Rcp when _zeros.NeedsCarefulReciprocal(instruction):
                Set($"{(sources[0].Modifier == Sm3Modifier.Negate ? "-" : "")}RCP({Source(sources[0] with { Modifier = Sm3Modifier.None }, 1)})");
                break;
            case Sm3Op.Rcp:
                Set($"rcp({Single(0)})");
                break;
            case Sm3Op.Rsq:
                Set($"RSQ({Single(0)})");
                break;
            case Sm3Op.Exp:
                Set($"exp2({Single(0)})");
                break;
            case Sm3Op.Log:
                Set($"LOG({Single(0)})");
                break;
            case Sm3Op.Pow:
                Set($"exp2({Product(new Factor($"LOG({Single(0)})"), Take(sources[1], [0]), guard)})");
                break;
            case Sm3Op.SinCos:
                Set($"float2(cos({Single(0)}), sin({Single(0)})).{written}");
                break;
            case Sm3Op.Max when _zeros.PositivePart(instruction) is >= 0 and var part:
                Set($"POS({Each(part)})");
                break;
            case Sm3Op.Min or Sm3Op.Max:
                Set($"{(instruction.Op == Sm3Op.Min ? "MN" : "MX")}({Source(sources[0], 4)}, {Source(sources[1], 4)}).{written}");
                break;
            case Sm3Op.Slt:
                Set($"({Each(0)} < {Each(1)} ? 1.0 : 0.0)");
                break;
            case Sm3Op.Sge:
                Set($"({NotLess(sources[0], sources[1], lanes)} ? 1.0 : 0.0)");
                break;
            case Sm3Op.Sgn:
                Set($"({Each(0)} == 0 ? 0.0 : {Each(0)} < 0 ? -1.0 : 1.0)");
                break;
            case Sm3Op.Cmp:
                Set($"({NotBelowZero(sources[0], lanes)} ? {Each(1)} : {Each(2)})");
                break;
            case Sm3Op.Frc:
                Set($"frac({Each(0)})");
                break;
            case Sm3Op.Abs:
                Set($"{_absolute}({Each(0)})");
                break;
            case Sm3Op.Dsx:
                Set($"ddx({Each(0)})");
                break;
            case Sm3Op.Dsy:
                Set($"ddy({Each(0)})");
                break;
            case Sm3Op.TexLd or Sm3Op.TexLdd or Sm3Op.TexLdl:
                Set($"{Sample(instruction)}.{string.Concat(lanes.Select(lane => Components[sources[1].Component(lane)]))}");
                break;
            case Sm3Op.TexKill:
                Line($"{When(instruction.Predicate)}if (any({Register(instruction.Destination!)}.{written} < 0)) discard;");
                break;
            case Sm3Op.SetP:
                Set(Comparison(instruction, lanes));
                break;
            case Sm3Op.If:
                Open($"[branch] if ({Single(0)}) {{");
                break;
            case Sm3Op.IfC:
                Open($"[branch] if ({Comparison(instruction, [0])}) {{");
                break;
            case Sm3Op.Else:
                Close("}");
                Open("else {");
                break;
            case Sm3Op.EndIf:
                Close("}");
                break;
            case Sm3Op.EndRep:
                _turns.Pop();
                Close("}");
                break;
            case Sm3Op.Rep:
                var pass = $"n{_names++}";
                Line(Start);
                Open($"[loop] for (int {pass} = 0; {pass} < {Register(sources[0])}.x; {pass}++) {{");
                _turns.Push(pass);
                break;
            case Sm3Op.Loop:
                var (turn, counter, values) = ($"n{_names}", $"aL{_names++}", Register(sources[1]));
                Line(Start);
                Line($"int {counter} = {values}.y;");
                Open($"[loop] for (int {turn} = 0; {turn} < {values}.x; {turn}++, {counter} += {values}.z) {{");
                _loops.Push(counter);
                _turns.Push(turn);
                break;
            case Sm3Op.EndLoop:
                _loops.Pop();
                _turns.Pop();
                Close("}");
                break;
            case Sm3Op.Break:
                Line($"{When(instruction.Predicate)}{Leave()}");
                break;
            case Sm3Op.BreakC:
                Line($"if ({Comparison(instruction, [0])}) {Leave()}");
                break;
            case Sm3Op.BreakP:
                Line($"if ({Single(0)}) {Leave()}");
                break;
            default:
                throw Sm3Shader.Unsupported($"シェーダーの命令 {instruction.Op.ToString().ToLowerInvariant()} ");
        }

        string Each(int source) => Source(sources[source], lanes);

        string Single(int source) => Source(sources[source], 1);

        // With one number on just one side Direct3D 9 adds the others first, in pairs, and multiplies once.
        string LongDot(int length)
        {
            var one = ZeroRule.SingleSide(sources, length);
            if (one < 0)
            {
                var (a, b) = Factors(sources[0], sources[1], [.. Enumerable.Range(0, length)], guard);
                return $"dot({a}, {b})";
            }

            var number = Take(sources[one], [0]);
            var (others, otherSign) = WithoutSign(sources[1 - one]);
            var sum = new Factor($"(({Place(0)} + {Place(1)}) + {(length == 3 ? Place(2) : $"({Place(2)} + {Place(3)})")})", otherSign);
            return one == 0 ? Product(number, sum, guard) : Product(sum, number, guard);

            string Place(int place) => Source(others, [place]);
        }

        // Not "break": where the condition of a break is asked for again after the loop, the compiler keeps the one
        // comparison for both, and AMD's driver takes it as true there if a side has a sign or is an absolute value.
        // (Measured with the driver 32.0.32031.5009; without signs some were still wrong, and WARP has no fault.) The
        // next turn does not begin: the counter is then at the highest number, which no count is above.
        string Leave() => $"{{ {_turns.Peek()} = 0x7FFFFFFE; continue; }}";

        string When(Sm3Operand? predicate) => predicate is null ? "" : $"if ({Source(predicate, 1)}) ";

        void Set(string value)
        {
            var target = $"{Register(instruction.Destination!)}.{written}";
            value = instruction.Destination!.Saturate ? _zeros.NeedsCarefulLimit(instruction) ? $"saturate(POS({value}))" : $"saturate({value})" : value;
            Line(instruction.Predicate is { } predicate ? $"{target} = {Source(predicate, lanes)} ? {value} : {target};" : $"{target} = {value};");
        }
    }

    private string Sample(Sm3Instruction instruction)
    {
        var sampler = instruction.Sources[1].Number;
        var place = instruction.Sources[0];
        if (!Samplers.TryGetValue(sampler, out var kind))
        {
            throw Sm3Shader.Unsupported($"宣言のないサンプラー s{sampler} ");
        }

        var dimensions = kind == TextureKind.Texture2D ? 2 : 3;
        var (at, last) = (Source(place, dimensions), Source(place, [3]));
        return $"t{sampler}." + instruction switch
        {
            { Op: Sm3Op.TexLdl } => $"SampleLevel(s{sampler}, {at}, {last})",
            { Op: Sm3Op.TexLdd } => $"SampleGrad(s{sampler}, {at}, {Source(instruction.Sources[2], dimensions)}, {Source(instruction.Sources[3], dimensions)})",
            { Control: 1 } => $"Sample(s{sampler}, {at} / {last})",
            { Control: 2 } => $"SampleBias(s{sampler}, {at}, {last})",
            _ => $"Sample(s{sampler}, {at})",
        };
    }
}
