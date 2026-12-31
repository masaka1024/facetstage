namespace FacetStage.Fx;

/// <summary>Kinds of registers in shader model 3, with the numbers of the bytecode.</summary>
internal enum Sm3Register { Temp = 0, Input = 1, Constant = 2, Address = 3, Output = 6, Int = 7, Color = 8, Depth = 9, Sampler = 10, Bool = 14, Loop = 15, Misc = 17, Predicate = 19 }

/// <summary>Instructions of shader model 3, with the numbers of the bytecode.</summary>
internal enum Sm3Op
{
    Nop = 0, Mov = 1, Add = 2, Sub = 3, Mad = 4, Mul = 5, Rcp = 6, Rsq = 7, Dp3 = 8, Dp4 = 9, Min = 10, Max = 11, Slt = 12, Sge = 13, Exp = 14, Log = 15,
    Lrp = 18, Frc = 19, Loop = 27, EndLoop = 29, Dcl = 31, Pow = 32, Crs = 33, Sgn = 34, Abs = 35, Nrm = 36, SinCos = 37,
    Rep = 38, EndRep = 39, If = 40, IfC = 41, Else = 42, EndIf = 43, Break = 44, BreakC = 45, Mova = 46, DefB = 47, DefI = 48,
    TexKill = 65, TexLd = 66, Def = 81, Cmp = 88, Dp2Add = 90, Dsx = 91, Dsy = 92, TexLdd = 93, SetP = 94, TexLdl = 95, BreakP = 96,
}

internal enum Sm3Modifier { None = 0, Negate = 1, Absolute = 11, NegativeAbsolute = 12, Not = 13 }

/// <param name="Lanes">For a destination the components it writes, one bit each; for a source its swizzle, two bits each.</param>
/// <param name="Relative">a0 or aL with the component to add to the number; null when the number is fixed.</param>
internal sealed record Sm3Operand(Sm3Register Register, int Number, int Lanes, Sm3Modifier Modifier, bool Saturate, bool Centroid, Sm3Operand? Relative)
{
    /// <summary>Which component of the register the source has at this place.</summary>
    public int Component(int place) => (Lanes >> (place * 2)) & 3;

    public bool Writes(int component) => (Lanes >> component & 1) != 0;
}

/// <param name="Control">The comparison of ifc, breakc and setp; 1 for a projected and 2 for a biased texld.</param>
/// <param name="Predicate">The instruction only writes the components where this is true.</param>
/// <param name="Words">The numbers of def and defi; for dcl its first word, which has usage or kind of texture.</param>
internal sealed record Sm3Instruction(Sm3Op Op, int Control, Sm3Operand? Destination, Sm3Operand[] Sources, Sm3Operand? Predicate, uint[] Words);

/// <summary>A shader of Direct3D 9, shader model 3, taken apart. Whatever is not known here is an error, never left out.</summary>
internal sealed class Sm3Shader
{
    private const uint VertexTag = 0xFFFE0300;
    private const uint PixelTag = 0xFFFF0300;
    private const uint PreshaderTag = 0x53455250;
    private const int Comment = 0xFFFE;
    private const int EndOfShader = 0xFFFF;
    private const int MaxNesting = 64;

    /// <summary>Has a destination or not, and the number of sources. dcl, def, defi and defb are read apart.</summary>
    private static readonly Dictionary<Sm3Op, (bool Destination, int Sources)> Shapes = new()
    {
        [Sm3Op.Nop] = (false, 0), [Sm3Op.Mov] = (true, 1), [Sm3Op.Add] = (true, 2), [Sm3Op.Sub] = (true, 2), [Sm3Op.Mad] = (true, 3), [Sm3Op.Mul] = (true, 2),
        [Sm3Op.Rcp] = (true, 1), [Sm3Op.Rsq] = (true, 1), [Sm3Op.Dp3] = (true, 2), [Sm3Op.Dp4] = (true, 2), [Sm3Op.Min] = (true, 2), [Sm3Op.Max] = (true, 2),
        [Sm3Op.Slt] = (true, 2), [Sm3Op.Sge] = (true, 2), [Sm3Op.Exp] = (true, 1), [Sm3Op.Log] = (true, 1), [Sm3Op.Lrp] = (true, 3), [Sm3Op.Frc] = (true, 1),
        [Sm3Op.Loop] = (false, 2), [Sm3Op.EndLoop] = (false, 0), [Sm3Op.Pow] = (true, 2), [Sm3Op.Crs] = (true, 2), [Sm3Op.Sgn] = (true, 3), [Sm3Op.Abs] = (true, 1),
        [Sm3Op.Nrm] = (true, 1), [Sm3Op.SinCos] = (true, 1), [Sm3Op.Rep] = (false, 1), [Sm3Op.EndRep] = (false, 0), [Sm3Op.If] = (false, 1), [Sm3Op.IfC] = (false, 2),
        [Sm3Op.Else] = (false, 0), [Sm3Op.EndIf] = (false, 0), [Sm3Op.Break] = (false, 0), [Sm3Op.BreakC] = (false, 2), [Sm3Op.Mova] = (true, 1),
        [Sm3Op.TexKill] = (true, 0), [Sm3Op.TexLd] = (true, 2), [Sm3Op.Cmp] = (true, 3), [Sm3Op.Dp2Add] = (true, 3), [Sm3Op.Dsx] = (true, 1), [Sm3Op.Dsy] = (true, 1),
        [Sm3Op.TexLdd] = (true, 4), [Sm3Op.SetP] = (true, 2), [Sm3Op.TexLdl] = (true, 2), [Sm3Op.BreakP] = (false, 1),
    };

    /// <exception cref="FormatException">The code is damaged or has something this translation does not know.</exception>
    public Sm3Shader(ReadOnlySpan<uint> words)
    {
        if (words.Length < 2 || words[0] is not (VertexTag or PixelTag))
        {
            throw Damaged();
        }

        IsPixel = words[0] == PixelTag;
        var at = 1;
        while (true)
        {
            var token = at < words.Length ? words[at++] : throw Damaged();
            var op = (int)(token & 0xFFFF);
            if (op == EndOfShader)
            {
                break;
            }

            // Comments have more bits for their length than instructions.
            var length = (int)(op == Comment ? token >> 16 & 0x7FFF : token >> 24 & 15);
            if (length > words.Length - at)
            {
                throw Damaged();
            }

            var rest = words.Slice(at, length);
            at += length;
            if (op == Comment)
            {
                ReadComment(rest);
            }
            else
            {
                Code.Add(Read(token, rest));
            }
        }

        CheckNesting();
    }

    public bool IsPixel { get; }

    public List<Sm3Instruction> Code { get; } = [];

    public TableEntry[] Table { get; private set; } = [];

    /// <summary>What D3DX computes before the draw, or null.</summary>
    public Preshader? Preshader { get; private set; }

    public static FormatException Unsupported(string what) => new($"{what}には対応していません。");

    private static FormatException Damaged() => new("コンパイラーが作ったシェーダーを読めません。");

    private void ReadComment(ReadOnlySpan<uint> words)
    {
        switch (words)
        {
            case [ConstantTable.Tag, .. var table]:
                Table = ConstantTable.Read(table);
                break;
            case [PreshaderTag, .. var preshader]:
                Preshader = new Preshader(preshader);
                break;
        }
    }

    private Sm3Instruction Read(uint token, ReadOnlySpan<uint> words)
    {
        var op = (Sm3Op)(token & 0xFFFF);
        var control = (int)(token >> 16 & 0xFF);
        var predicated = (token & 1 << 28) != 0;
        if ((token & 0xE0000000) != 0)
        {
            throw Damaged();
        }

        var at = 0;
        switch (op)
        {
            case Sm3Op.Dcl:
                return words.Length == 2 ? new Sm3Instruction(op, 0, ReadDestination(words[1..], ref at), [], null, [words[0]]) : throw Damaged();
            case Sm3Op.Def or Sm3Op.DefI:
                return words.Length == 5 ? new Sm3Instruction(op, 0, ReadDestination(words, ref at), [], null, [.. words[1..]]) : throw Damaged();
        }

        if (!Shapes.TryGetValue(op, out var shape))
        {
            throw Unsupported($"シェーダーの命令 {(Enum.IsDefined(op) ? op.ToString().ToLowerInvariant() : (int)op)} ");
        }

        // Comparisons are > == >= < != <=.
        var allowed = op switch
        {
            Sm3Op.IfC or Sm3Op.BreakC or Sm3Op.SetP => control is >= 1 and <= 6,
            Sm3Op.TexLd => control <= 2,
            _ => control == 0,
        };
        if (!allowed)
        {
            throw Unsupported($"シェーダーの命令 {op.ToString().ToLowerInvariant()} の種類 {control} ");
        }

        var destination = shape.Destination ? ReadDestination(words, ref at) : null;
        var predicate = predicated ? ReadSource(words, ref at) : null;
        var sources = new Sm3Operand[shape.Sources];
        for (var i = 0; i < sources.Length; i++)
        {
            sources[i] = ReadSource(words, ref at);
        }

        return at == words.Length ? new Sm3Instruction(op, control, destination, sources, predicate, []) : throw Damaged();
    }

    private Sm3Operand ReadDestination(ReadOnlySpan<uint> words, ref int at)
    {
        var word = at < words.Length ? words[at++] : throw Damaged();
        var relative = (word & 1 << 13) != 0 ? ReadSource(words, ref at) : null;

        // Partial precision (2) changes nothing on the GPUs of today. The shift is of shader model 1.
        var modifier = word >> 20 & 15;
        if ((modifier & 8) != 0 || (word >> 24 & 15) != 0)
        {
            throw Unsupported("シェーダーの書き込み先の修飾 ");
        }

        return new Sm3Operand(Register(word), (int)(word & 0x7FF), (int)(word >> 16 & 15), Sm3Modifier.None, (modifier & 1) != 0, (modifier & 4) != 0, relative);
    }

    private Sm3Operand ReadSource(ReadOnlySpan<uint> words, ref int at)
    {
        var word = at < words.Length ? words[at++] : throw Damaged();
        Sm3Operand? relative = null;
        if ((word & 1 << 13) != 0)
        {
            relative = ReadSource(words, ref at);
            if (relative is not { Register: Sm3Register.Address or Sm3Register.Loop, Relative: null, Modifier: Sm3Modifier.None } || (IsPixel && relative.Register == Sm3Register.Address))
            {
                throw Damaged();
            }
        }

        var modifier = (Sm3Modifier)(word >> 24 & 15);
        return Enum.IsDefined(modifier)
            ? new Sm3Operand(Register(word), (int)(word & 0x7FF), (int)(word >> 16 & 0xFF), modifier, false, false, relative)
            : throw Unsupported($"シェーダーの読み取りの修飾 {(int)modifier} ");
    }

    private static Sm3Register Register(uint word)
    {
        var register = (Sm3Register)(word >> 28 & 7 | word >> 8 & 0x18);
        return Enum.IsDefined(register) ? register : throw Unsupported($"シェーダーのレジスター {(int)register} ");
    }

    /// <summary>So that everything after this can rely on each if, loop and rep having its end.</summary>
    private void CheckNesting()
    {
        var open = new Stack<Sm3Op>();
        foreach (var op in Code.Select(instruction => instruction.Op))
        {
            switch (op)
            {
                case Sm3Op.If or Sm3Op.IfC:
                    open.Push(Sm3Op.EndIf);
                    break;
                case Sm3Op.Loop:
                    open.Push(Sm3Op.EndLoop);
                    break;
                case Sm3Op.Rep:
                    open.Push(Sm3Op.EndRep);
                    break;
                case Sm3Op.Else:
                    if (!open.TryPop(out var inside) || inside != Sm3Op.EndIf)
                    {
                        throw Damaged();
                    }

                    open.Push(Sm3Op.Else);
                    break;
                case Sm3Op.EndIf or Sm3Op.EndLoop or Sm3Op.EndRep:
                    if (!open.TryPop(out var expected) || (expected == Sm3Op.Else ? Sm3Op.EndIf : expected) != op)
                    {
                        throw Damaged();
                    }

                    break;
                case Sm3Op.Break or Sm3Op.BreakC or Sm3Op.BreakP:
                    if (!open.Contains(Sm3Op.EndLoop) && !open.Contains(Sm3Op.EndRep))
                    {
                        throw Damaged();
                    }

                    break;
            }

            if (open.Count > MaxNesting)
            {
                throw Damaged();
            }
        }

        if (open.Count > 0)
        {
            throw Damaged();
        }
    }
}
