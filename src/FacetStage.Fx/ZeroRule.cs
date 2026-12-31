namespace FacetStage.Fx;

/// <summary>Which places of the two factors of a product have to be replaced by 0 where the other one is 0, one bit each.</summary>
/// <param name="First">Of a product by component the components written, of a scalar product those multiplied; for a scalar product with one number on a side only bit 0 counts.</param>
internal readonly record struct ZeroGuard(int First, int Second)
{
    public static ZeroGuard operator |(ZeroGuard a, ZeroGuard b) => new(a.First | b.First, a.Second | b.Second);
}

/// <summary>
/// In Direct3D 9 0 times anything is 0, also 0 times infinity and 0 times NaN, for which a DX12 GPU gives NaN.
/// Guarding every product would cost much, so this follows through the shader where infinity and NaN can come from
/// at all: textures, divisions, roots and powers, on the GPU or in the part that ran on the CPU, and for a pixel
/// shader what the vertex shader hands on.
/// <para>
/// Two limits remain where 0 times the number gives NaN here and 0 in Direct3D 9. A parameter to which the
/// application itself gave infinity or NaN; <see cref="ConstantValues.HasNonFinite"/> tells of those. And sums and
/// products of ordinary numbers that get too large for a float, such as (1e20 * 1e20) * 0. Vertex data counts as finite.
/// A third one is about a sign only: a product that gets too small for a float keeps its sign in Direct3D 9, so
/// 1 / (-1e-30 * 1e-30) is -infinity there and infinity here. The same happens where a branch, a loop, min, max or a
/// subtraction leaves open whether a zero comes from a product.
/// </para>
/// </summary>
internal sealed class ZeroRule
{
    /// <summary>A number at least this large has a reciprocal and a root that count as ordinary numbers.</summary>
    private const float Floor = 1e-12f;

    /// <summary>From here on a small factor is enough for infinity.</summary>
    private const float Large = 1e30f;

    /// <summary>Smaller ones are 0 for the GPU.</summary>
    private const float SmallestNormal = 1.17549435e-38f;

    /// <summary>What has to be reckoned with for one number. Where two ways meet, everything of both.</summary>
    [Flags]
    private enum Facts
    {
        None = 0,

        /// <summary>May be infinite or NaN.</summary>
        Wild = 1,

        /// <summary>May be so large that any sum or product with it is infinite, as the logarithm of 0.</summary>
        Huge = 2,

        /// <summary>May be something else than 1 / sqrt of a finite number, whose reciprocal is finite again.</summary>
        NoRoot = 4,

        /// <summary>May be less than <see cref="Floor"/>, or NaN.</summary>
        MaybeSmall = 8,

        /// <summary>The HLSL compiler may know that it is not negative, or see a limit in it that it finds needless before a "saturate".</summary>
        Foldable = 16,

        /// <summary>May be -0 from a product with 0, which is always +0 in Direct3D 9. Only a reciprocal shows it.</summary>
        MinusZero = 32,

        /// <summary>May be negative or -0.</summary>
        MaybeMinus = 64,

        Ordinary = NoRoot | MaybeSmall | MaybeMinus,
    }

    private readonly Sm3Shader _shader;
    private readonly IReadOnlyDictionary<int, float[]> _literals;
    private readonly HashSet<int> _wildConstants;
    private readonly IReadOnlySet<int> _wildInputs;
    private readonly HashSet<int> _wildOutputs = [];
    private bool _anyWildOutput;

    /// <summary>What is known at the start of each loop; grows until nothing new comes from its end.</summary>
    private readonly Dictionary<Sm3Instruction, State> _loops = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<Sm3Instruction, ZeroGuard> _guards = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Sm3Instruction> _carefulLimits = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Sm3Instruction> _carefulAbsolutes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Sm3Instruction> _carefulReciprocals = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Sm3Instruction, int> _positiveParts = new(ReferenceEqualityComparer.Instance);
    private State _state = new();

    /// <param name="literals">The values of the constant registers that "def" sets.</param>
    /// <param name="wildInputs">Components of input registers, counted as register * 4 + component, that may be infinite or NaN.</param>
    public ZeroRule(Sm3Shader shader, IReadOnlyDictionary<int, float[]> literals, IReadOnlySet<int> wildInputs)
    {
        _shader = shader;
        _literals = literals;
        _wildInputs = wildInputs;
        _wildConstants = shader.Preshader?.WildResults() ?? [];
        while (Pass())
        {
        }
    }

    public ZeroGuard Of(Sm3Instruction instruction) => _guards.GetValueOrDefault(instruction);

    /// <summary>
    /// Whether "saturate" of its result needs care: Direct3D 9 makes 0 of NaN, but the HLSL compiler leaves out the
    /// half of the limit it finds needless, and then NaN becomes 1.
    /// </summary>
    public bool NeedsCarefulLimit(Sm3Instruction instruction) => _carefulLimits.Contains(instruction);

    /// <summary>
    /// Whether an absolute value it takes may be NaN. The compiler then must not learn that the number is not
    /// negative: it would leave out limits and comparisons after it that decide what becomes of NaN. Or whether the
    /// compiler may know the sign already: from -abs(-abs(a)) it was seen to make +abs(a), with ordinary numbers.
    /// </summary>
    public bool NeedsCarefulAbsolute(Sm3Instruction instruction) => _carefulAbsolutes.Contains(instruction);

    /// <summary>
    /// The source of a "max" of which this takes the larger of it and 0, or -1 for any other "max". The compiler would
    /// join it with a "min" before it, which then loses that the smaller of NaN and 1 is 1.
    /// </summary>
    public int PositivePart(Sm3Instruction instruction) => _positiveParts.GetValueOrDefault(instruction, -1);

    /// <summary>Whether the divisor may be -0 where Direct3D 9 has +0, which would turn the sign of the infinity.</summary>
    public bool NeedsCarefulReciprocal(Sm3Instruction instruction) => _carefulReciprocals.Contains(instruction);

    /// <summary>Whether this component of an output register of a vertex shader may be infinite or NaN.</summary>
    public bool IsWildOutput(int register, int component) => _anyWildOutput || _wildOutputs.Contains((register * 4) + component);

    /// <summary>
    /// The only side of a scalar product on which all factors are the same number, or -1. Direct3D 9 then adds up the
    /// other side first and multiplies once. With one number on each side it multiplies first, as always.
    /// </summary>
    public static int SingleSide(Sm3Operand[] sources, int length)
    {
        var (first, second) = (IsSingle(sources[0]), IsSingle(sources[1]));
        return first == second ? -1 : first ? 0 : 1;

        bool IsSingle(Sm3Operand source) => Enumerable.Range(1, length - 1).All(place => source.Component(place) == source.Component(0));
    }

    /// <summary>For the temporaries, by register * 4 + component. One that was never written is 0.</summary>
    private sealed class State
    {
        private const Facts Unwritten = Facts.Ordinary & ~Facts.MaybeMinus;

        private readonly Dictionary<int, Facts> _facts = [];

        public Facts Of(int register, int component) => _facts.GetValueOrDefault((register * 4) + component, Unwritten);

        /// <param name="certain">Whether the write always happens; otherwise the old value may stay.</param>
        public void Write(int register, int component, Facts facts, bool certain) =>
            _facts[(register * 4) + component] = certain ? facts : facts | Of(register, component);

        public State Copy()
        {
            var copy = new State();
            foreach (var (place, facts) in _facts)
            {
                copy._facts[place] = facts;
            }

            return copy;
        }

        /// <summary>Makes this true for either state; the result is whether that changed anything.</summary>
        public bool Join(State other)
        {
            var changed = false;
            foreach (var place in _facts.Keys.Union(other._facts.Keys).ToArray())
            {
                var old = _facts.GetValueOrDefault(place, Unwritten);
                var both = old | other._facts.GetValueOrDefault(place, Unwritten);
                changed |= both != old;
                _facts[place] = both;
            }

            return changed;
        }
    }

    /// <summary>Goes once through the code; true when the start of a loop turned out to know less than thought.</summary>
    private bool Pass()
    {
        var again = false;
        _state = new State();
        var branches = new Stack<State>();
        var loops = new Stack<(Sm3Instruction Start, State Exit)>();
        foreach (var instruction in _shader.Code)
        {
            switch (instruction.Op)
            {
                case Sm3Op.If or Sm3Op.IfC:
                    branches.Push(_state.Copy());
                    break;
                case Sm3Op.Else:
                    var before = branches.Pop();
                    branches.Push(_state);
                    _state = before;
                    break;
                case Sm3Op.EndIf:
                    _state.Join(branches.Pop());
                    break;
                case Sm3Op.Loop or Sm3Op.Rep:
                    if (_loops.TryGetValue(instruction, out var known))
                    {
                        _state.Join(known);
                    }

                    loops.Push((instruction, _state.Copy()));
                    break;
                case Sm3Op.Break or Sm3Op.BreakC or Sm3Op.BreakP:
                    loops.Peek().Exit.Join(_state);
                    break;
                case Sm3Op.EndLoop or Sm3Op.EndRep:
                    var (start, exit) = loops.Pop();
                    if (_loops.TryGetValue(start, out var earlier))
                    {
                        again |= earlier.Join(_state);
                    }
                    else
                    {
                        _loops[start] = _state.Copy();
                        again = true;
                    }

                    _state.Join(exit);
                    break;
                default:
                    Follow(instruction);
                    break;
            }
        }

        return again;
    }

    private void Follow(Sm3Instruction instruction)
    {
        if (instruction.Destination is not { } destination || instruction.Op is Sm3Op.Dcl or Sm3Op.Def or Sm3Op.DefI or Sm3Op.TexKill)
        {
            return;
        }

        var guard = GuardOf(instruction);
        if (guard != default)
        {
            _guards[instruction] = _guards.GetValueOrDefault(instruction) | guard;
        }

        FindCare(instruction, destination);
        var foldable = IsFoldable(instruction) ? Facts.Foldable : 0;
        var results = new Dictionary<int, Facts>();
        foreach (var component in Enumerable.Range(0, 4).Where(destination.Writes))
        {
            var facts = (Result(instruction, component) & ~(Facts.Foldable | Facts.MinusZero | Facts.MaybeMinus)) | foldable
                | (MayBeMinusZero(instruction, component) ? Facts.MinusZero : 0) | (MayBeMinus(instruction, component) ? Facts.MaybeMinus : 0);
            if ((facts & (Facts.Wild | Facts.MaybeMinus)) == 0 && Addend(instruction, component) >= Floor)
            {
                facts &= ~Facts.MaybeSmall;
            }

            if (destination.Saturate)
            {
                if ((facts & Facts.Wild) != 0 && foldable != 0)
                {
                    _carefulLimits.Add(instruction);
                }

                facts = (Facts.Ordinary & ~Facts.MaybeMinus) | Facts.Foldable;
            }

            results[component] = facts;
        }

        // Only now, because in "mov r0.xz, r0.yyx" the second component still reads the old value of the first.
        foreach (var (component, facts) in results)
        {
            switch (destination.Register)
            {
                case Sm3Register.Temp:
                    _state.Write(destination.Number, component, facts, instruction.Predicate is null);
                    break;
                case Sm3Register.Output when IsUnsafe(facts):
                    _wildOutputs.Add((destination.Number * 4) + component);
                    _anyWildOutput |= destination.Relative is not null;
                    break;
            }
        }
    }

    private void FindCare(Sm3Instruction instruction, Sm3Operand destination)
    {
        var sources = instruction.Sources;
        // For cmp a negative absolute value is not less than 0 only when it is 0, with NaN as without.
        var harmless = instruction.Op == Sm3Op.Cmp && sources[0].Modifier == Sm3Modifier.NegativeAbsolute ? 1 : 0;
        if (sources.Skip(harmless).Any(source => TakesAbsolute(source, Facts.Wild)) || sources.Any(source => TakesAbsolute(source, Facts.Foldable)))
        {
            _carefulAbsolutes.Add(instruction);
        }

        if (instruction.Op == Sm3Op.Rcp && sources[0].Modifier is Sm3Modifier.None or Sm3Modifier.Negate
            && (Of(sources[0], 0) & (Facts.MinusZero | Facts.MaybeSmall)) == (Facts.MinusZero | Facts.MaybeSmall))
        {
            _carefulReciprocals.Add(instruction);
        }

        bool TakesAbsolute(Sm3Operand source, Facts of) => (instruction.Op == Sm3Op.Abs || source.Modifier is Sm3Modifier.Absolute or Sm3Modifier.NegativeAbsolute)
            && Enumerable.Range(0, 4).Any(place => (Of(source, place) & of) != 0);

        if (instruction.Op == Sm3Op.Max)
        {
            var places = Enumerable.Range(0, 4).Where(destination.Writes).ToArray();
            var zero = Array.FindIndex(sources, source => places.All(place => Signed(source, place) == 0));
            if (zero >= 0 && IsFoldable(instruction) && places.Any(place => IsWild(sources[1 - zero], place)))
            {
                _positiveParts[instruction] = 1 - zero;
            }
        }
    }

    private bool MayBeMinusZero(Sm3Instruction instruction, int component)
    {
        var sources = instruction.Sources;
        switch (instruction.Op)
        {
            case Sm3Op.Mov or Sm3Op.Abs:
                return Passes(0, component);
            case Sm3Op.Cmp:
                return Passes(1, component) || Passes(2, component);
            case Sm3Op.Min or Sm3Op.Max:
                return Passes(0, component) || Passes(1, component);
            case Sm3Op.Add:
                return Adds(Passes(0, component), 1, component) || Adds(Passes(1, component), 0, component);
            case Sm3Op.Mul or Sm3Op.Dp3 or Sm3Op.Dp4:
                return MayBeMinus(instruction, component);
            case Sm3Op.Mad:
                return Adds(IsMinusProduct(sources, component), 2, component);
            case Sm3Op.Dp2Add:
                return Adds(IsMinusProduct(sources, 0) || IsMinusProduct(sources, 1), 2, 0);
            case Sm3Op.Nrm:
                return true;
            default:
                return false;
        }

        // A sum with 0 is never -0, but a driver of DX12 was seen to leave the 0 out.
        bool Adds(bool product, int addend, int place) => Signed(sources[addend], place) is { } number
            ? number == 0 && (product || !float.IsNegative(number))
            : product && IsMinus(sources[addend], place);

        // With a sign the +0 of Direct3D 9 becomes a -0 that counts.
        bool Passes(int source, int place) => sources[source].Modifier == Sm3Modifier.None && (Of(sources[source], place) & Facts.MinusZero) != 0;
    }

    private bool MayBeMinus(Sm3Instruction instruction, int component)
    {
        var sources = instruction.Sources;
        return instruction.Op switch
        {
            Sm3Op.Abs or Sm3Op.Exp or Sm3Op.Rsq or Sm3Op.Frc => false,
            Sm3Op.Mov => IsMinus(sources[0], component),
            Sm3Op.Rcp => IsMinus(sources[0], 0),
            Sm3Op.Cmp => IsMinus(sources[1], component) || IsMinus(sources[2], component),
            Sm3Op.Max when Signed(sources[0], component) > 0 || Signed(sources[1], component) > 0 => false,
            Sm3Op.Add or Sm3Op.Min or Sm3Op.Max => IsMinus(sources[0], component) || IsMinus(sources[1], component),
            Sm3Op.Mul => IsMinusProduct(sources, component),
            Sm3Op.Mad => IsMinusProduct(sources, component) || IsMinus(sources[2], component),
            Sm3Op.Dp2Add => IsMinusProduct(sources, 0) || IsMinusProduct(sources, 1) || IsMinus(sources[2], 0),
            Sm3Op.Dp3 => Enumerable.Range(0, 3).Any(place => IsMinusProduct(sources, place)),
            Sm3Op.Dp4 => Enumerable.Range(0, 4).Any(place => IsMinusProduct(sources, place)),
            _ => true,
        };
    }

    private bool IsMinus(Sm3Operand source, int place) => source.Modifier switch
    {
        Sm3Modifier.Absolute => false,
        Sm3Modifier.None => Signed(source, place) is { } number ? float.IsNegative(number) : (Of(source, place) & Facts.MaybeMinus) != 0,
        _ => Signed(source, place) is not { } number || float.IsNegative(number),
    };

    private bool IsMinusProduct(Sm3Operand[] sources, int place) =>
        !(sources[0].Modifier == sources[1].Modifier && IsSameNumber(sources[0], sources[1], place)) && (IsMinus(sources[0], place) || IsMinus(sources[1], place));

    /// <summary>The literal a sum adds to the rest, or null.</summary>
    private float? Addend(Sm3Instruction instruction, int component) => instruction.Op switch
    {
        Sm3Op.Add => Signed(instruction.Sources[0], component) ?? Signed(instruction.Sources[1], component),
        Sm3Op.Mad => Signed(instruction.Sources[2], component),
        Sm3Op.Dp2Add => Signed(instruction.Sources[2], 0),
        _ => null,
    };

    /// <summary>Whether the compiler may know the sign of a result: of a sum or a product only when it knows that of every part.</summary>
    private bool IsFoldable(Sm3Instruction instruction)
    {
        var sources = instruction.Sources;
        return instruction.Op switch
        {
            Sm3Op.Exp or Sm3Op.Pow or Sm3Op.Rsq or Sm3Op.Frc => true,
            Sm3Op.Min => sources.Any(IsLiteral) || sources.All(IsKnown),
            Sm3Op.Max => sources.Any(IsKnown),
            Sm3Op.Cmp => IsKnown(sources[1]) && IsKnown(sources[2]),
            Sm3Op.Mov or Sm3Op.Abs or Sm3Op.Rcp or Sm3Op.Add or Sm3Op.Mul or Sm3Op.Mad or Sm3Op.Lrp or Sm3Op.Dp2Add or Sm3Op.Dp3 or Sm3Op.Dp4 => sources.All(IsKnown),
            _ => false,
        };

        bool IsLiteral(Sm3Operand source) => source.Register == Sm3Register.Constant && source.Relative is null && _literals.ContainsKey(source.Number);

        bool IsKnown(Sm3Operand source) => IsLiteral(source) || source.Modifier is Sm3Modifier.Absolute or Sm3Modifier.NegativeAbsolute
            || (source.Register == Sm3Register.Temp && Enumerable.Range(0, 4).Any(place => (_state.Of(source.Number, source.Component(place)) & Facts.Foldable) != 0));
    }

    /// <summary>What to reckon with for one component of a result.</summary>
    private Facts Result(Sm3Instruction instruction, int component)
    {
        var sources = instruction.Sources;
        switch (instruction.Op)
        {
            case Sm3Op.Mov:
                return Of(sources[0], component);
            case Sm3Op.Abs:
                return Of(sources[0], component) | (sources[0].Modifier == Sm3Modifier.None ? 0 : Facts.MaybeSmall);
            case Sm3Op.Cmp:
                return Of(sources[1], component) | Of(sources[2], component);
            case Sm3Op.Min or Sm3Op.Max:
                var (a, b) = (Of(sources[0], component), Of(sources[1], component));

                // Where one is NaN the other one is the result.
                var small = instruction.Op == Sm3Op.Min ? a | b : a & b;
                return ((a | b) & (Facts.Wild | Facts.Huge)) | Facts.NoRoot | (small & Facts.MaybeSmall);
            case Sm3Op.Add:
                return AnyUnsafe(2) | Facts.NoRoot | ((Of(sources[0], component) | Of(sources[1], component)) & Facts.MaybeSmall);
            case Sm3Op.Sub or Sm3Op.Dsx or Sm3Op.Dsy:
                return AnyUnsafe(sources.Length) | Facts.Ordinary;
            case Sm3Op.Mul:
                return IsShrunk(sources[0], sources[1]) || IsShrunk(sources[1], sources[0]) ? Facts.Huge | Facts.Ordinary : AnyUnsafe(2) | Facts.Ordinary;
            case Sm3Op.Mad or Sm3Op.Lrp:
                return AnyUnsafe(3) | Facts.Ordinary;
            case Sm3Op.Dp2Add:
                return (AreUnsafe(2) || IsUnsafe(Of(sources[2], 0)) ? Facts.Wild : 0) | Facts.Ordinary;
            case Sm3Op.Dp3 or Sm3Op.Crs:
                return (AreUnsafe(3) ? Facts.Wild : 0) | Facts.Ordinary;
            case Sm3Op.Dp4:
                return (AreUnsafe(4) ? Facts.Wild : 0) | Facts.Ordinary;
            case Sm3Op.Nrm:
                // In a pixel shader the factor itself is always finite, but the fourth component can get too large with it.
                return (component == 3 || !_shader.IsPixel || Enumerable.Range(0, 3).Any(place => IsWild(sources[0], place)) ? Facts.Wild : 0) | Facts.Ordinary;
            case Sm3Op.Rcp:
                var divisor = Of(sources[0] with { Modifier = Sm3Modifier.None }, 0);
                return ((divisor & Facts.NoRoot) == 0 || (divisor & Facts.MaybeSmall) == 0 ? 0 : Facts.Wild) | Facts.Ordinary;
            case Sm3Op.Rsq:
                var number = Of(sources[0] with { Modifier = Sm3Modifier.None }, 0);
                return ((number & Facts.MaybeSmall) == 0 ? 0 : Facts.Wild) | ((number & Facts.Wild) == 0 ? 0 : Facts.NoRoot) | Facts.MaybeSmall;
            case Sm3Op.Log:
                return (IsWild(sources[0], 0) ? Facts.Wild : 0) | Facts.Huge | Facts.Ordinary;
            case Sm3Op.Frc:
                return (Of(sources[0], component) & Facts.Wild) | Facts.Ordinary;
            case Sm3Op.SinCos:
                return (Of(sources[0], 0) & Facts.Wild) | Facts.Ordinary;
            case Sm3Op.Exp or Sm3Op.Pow or Sm3Op.TexLd or Sm3Op.TexLdd or Sm3Op.TexLdl:
                return Facts.Wild | Facts.Ordinary;
            default:
                return Facts.Ordinary; // comparisons
        }

        Facts AnyUnsafe(int count) => Enumerable.Range(0, count).Any(k => IsUnsafe(Of(sources[k], component))) ? Facts.Wild : 0;

        bool AreUnsafe(int length) => Enumerable.Range(0, length).Any(place => IsUnsafe(Of(sources[0], place)) || IsUnsafe(Of(sources[1], place)));

        bool IsShrunk(Sm3Operand large, Sm3Operand factor) => !IsWild(large, component) && Literal(factor, component) is >= -1 and <= 1;
    }

    private ZeroGuard GuardOf(Sm3Instruction instruction)
    {
        var sources = instruction.Sources;
        var written = instruction.Destination!.Lanes;
        switch (instruction.Op)
        {
            case Sm3Op.Mul or Sm3Op.Mad:
                return Where(written, place => Guard(sources[0], sources[1], place));
            case Sm3Op.Lrp:
                // The second factor is a difference.
                return Where(written, place => (IsWild(sources[0], place), IsUnsafe(Of(sources[1], place) | Of(sources[2], place))));
            case Sm3Op.Dp2Add:
                return Where(3, place => Guard(sources[0], sources[1], place));
            case Sm3Op.Dp3 or Sm3Op.Dp4:
                var length = instruction.Op == Sm3Op.Dp3 ? 3 : 4;
                var single = SingleSide(sources, length);
                return single < 0 ? Where((1 << length) - 1, place => Guard(sources[0], sources[1], place)) : GuardOfSum(sources[single], sources[1 - single], single, length);
            case Sm3Op.Crs:
                return new ZeroGuard(Enumerable.Range(0, 3).Any(place => IsWild(sources[0], place)) ? 7 : 0, Enumerable.Range(0, 3).Any(place => IsWild(sources[1], place)) ? 7 : 0);
            case Sm3Op.Nrm:
                return Where(written, place => (IsWild(sources[0], place), !_shader.IsPixel));
            case Sm3Op.Pow:
                return new ZeroGuard(IsWild(sources[0], 0) ? 1 : 0, IsWild(sources[1], 0) ? 1 : 0);
            default:
                return default;
        }
    }

    /// <summary>Of one number times the sum of the others: that sum can be 0 although none of its parts is.</summary>
    private ZeroGuard GuardOfSum(Sm3Operand one, Sm3Operand others, int side, int length)
    {
        var places = Enumerable.Range(0, length).ToArray();
        var literals = places.Select(place => Signed(others, place)).ToArray();
        var sumMayBeZero = literals.Any(number => number is null)
            || Math.Abs(literals.Sum(number => (double)number!)) <= Math.Max(1e-6 * literals.Max(number => Math.Abs((double)number!)), SmallestNormal);
        var guardsOne = IsWild(one, 0) && sumMayBeZero ? 1 : 0;
        var guardsSum = places.Any(place => IsUnsafe(Of(others, place))) && MayBeZero(one, 0) ? 1 : 0;
        return side == 0 ? new ZeroGuard(guardsOne, guardsSum) : new ZeroGuard(guardsSum, guardsOne);
    }

    private static ZeroGuard Where(int places, Func<int, (bool First, bool Second)> guard)
    {
        var all = default(ZeroGuard);
        foreach (var place in Enumerable.Range(0, 4).Where(place => (places >> place & 1) != 0))
        {
            var (first, second) = guard(place);
            all |= new ZeroGuard(first ? 1 << place : 0, second ? 1 << place : 0);
        }

        return all;
    }

    private (bool First, bool Second) Guard(Sm3Operand first, Sm3Operand second, int place) =>
        IsSameNumber(first, second, place)
            ? (false, false) // a square: both are 0 or neither
            : (IsWild(first, place) && MayBeZero(second, place), IsWild(second, place) && MayBeZero(first, place));

    private static bool IsSameNumber(Sm3Operand first, Sm3Operand second, int place) =>
        first.Register == second.Register && first.Number == second.Number && first.Relative is null && second.Relative is null && first.Component(place) == second.Component(place);

    private static bool IsUnsafe(Facts facts) => (facts & (Facts.Wild | Facts.Huge)) != 0;

    private bool IsWild(Sm3Operand source, int place) => (Of(source, place) & Facts.Wild) != 0;

    /// <summary>What to reckon with for a source, with its modifier.</summary>
    private Facts Of(Sm3Operand source, int place)
    {
        var facts = source.Register switch
        {
            Sm3Register.Temp => _state.Of(source.Number, source.Component(place)),
            Sm3Register.Input => _wildInputs.Count > 0 && (source.Relative is not null || _wildInputs.Contains((source.Number * 4) + source.Component(place))) ? Facts.Wild | Facts.Ordinary : Facts.Ordinary,
            Sm3Register.Constant when source.Relative is not null =>
                _wildConstants.Count > 0 || _literals.Values.Any(numbers => numbers.Any(number => IsUnsafe(OfLiteral(number)))) ? Facts.Wild | Facts.Ordinary : Facts.Ordinary,
            Sm3Register.Constant when Literal(source, place) is { } number => OfLiteral(number),
            Sm3Register.Constant when _wildConstants.Contains((source.Number * 4) + source.Component(place)) => Facts.Wild | Facts.Ordinary,
            _ => Facts.Ordinary,
        };
        return facts | (source.Modifier is Sm3Modifier.None or Sm3Modifier.Absolute ? 0 : Facts.MaybeSmall);
    }

    private static Facts OfLiteral(float number) =>
        Facts.NoRoot | (number >= Floor ? 0 : Facts.MaybeSmall) | (!float.IsFinite(number) ? Facts.Wild : Math.Abs(number) >= Large ? Facts.Huge : 0);

    private bool MayBeZero(Sm3Operand source, int place) => Literal(source, place) is not { } number || Math.Abs(number) < SmallestNormal;

    /// <summary>A literal without its modifier; null for anything else.</summary>
    private float? Literal(Sm3Operand source, int place) =>
        source is { Register: Sm3Register.Constant, Relative: null } && _literals.TryGetValue(source.Number, out var numbers) ? numbers[source.Component(place)] : null;

    private float? Signed(Sm3Operand source, int place) => source.Modifier switch
    {
        Sm3Modifier.Negate => -Literal(source, place),
        Sm3Modifier.Absolute => Literal(source, place) is { } number ? Math.Abs(number) : null,
        Sm3Modifier.NegativeAbsolute => Literal(source, place) is { } number ? -Math.Abs(number) : null,
        _ => Literal(source, place),
    };
}
