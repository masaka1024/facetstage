using System.Text;

namespace FacetStage.Fx;

/// <summary>
/// Reads the outer level of an effect: types and global variables. Functions are left to the
/// shader compiler. Techniques and values are in the other parts of this class.
/// </summary>
internal sealed partial class FxParser
{
    private static readonly HashSet<string> Modifiers =
    [
        "static", "const", "shared", "uniform", "extern", "volatile", "row_major", "column_major", "inline", "precise",
        "in", "out", "inout", "nointerpolation", "linear", "centroid", "noperspective", "sample",
    ];

    private readonly ExpandedSource _source;
    private readonly FxReader _reader;

    /// <summary>In all global variables that are structs.</summary>
    private long _structNumbers;

    public FxParser(ExpandedSource source)
    {
        _source = source;
        _reader = new FxReader(FxLexer.Read(source), source.Files);
    }

    public List<FxParam> Params { get; } = [];

    public List<FxSampler> Samplers { get; } = [];

    public List<FxTechnique> Techniques { get; } = [];

    public List<FxWarning> Warnings { get; } = [];

    public FxSymbols Symbols { get; } = new();

    public void Parse()
    {
        while (!_reader.AtEnd)
        {
            var token = _reader.Current;
            if (_reader.Accept(';'))
            {
                continue;
            }

            if (token.Is('['))
            {
                _reader.SkipOne();
            }
            else if (token.IsWord("technique") || token.IsWord("technique10") || token.IsWord("technique11"))
            {
                ReadTechnique();
            }
            else if (token is { Kind: TokenKind.Word, Text: "typedef" })
            {
                ReadTypedef();
            }
            else if (token is { Kind: TokenKind.Word, Text: "cbuffer" or "tbuffer" })
            {
                throw _reader.Fail(token, "cbufferはDirectX 9のエフェクトでは使えません。");
            }
            else
            {
                ReadDeclaration();
            }
        }

        ResolveTextures();
    }

    private HashSet<string> ReadModifiers()
    {
        var modifiers = new HashSet<string>();
        while (_reader.Current.Kind == TokenKind.Word && Modifiers.Contains(_reader.Current.Text))
        {
            modifiers.Add(_reader.Next().Text);
        }

        return modifiers;
    }

    private void ReadTypedef()
    {
        _reader.Next();
        ReadModifiers();
        var type = ReadType();
        do
        {
            var name = _reader.ExpectWord("型の名前");
            Symbols.Typedefs[name] = type with { Dimensions = [.. ReadDimensions(), .. type.Dimensions] };
        }
        while (_reader.Accept(','));

        _reader.Expect(';');
    }

    private TypeRef ReadType()
    {
        var token = _reader.Current;
        var word = _reader.ExpectWord("型の名前");
        if (word == "struct")
        {
            // "struct Name { ... }" makes a type; "struct Name" only names one.
            var name = _reader.Current.Is('{') ? $"（{token.Line}行目の構造体）" : _reader.ExpectWord("構造体の名前");
            if (_reader.Current.Is('{'))
            {
                var made = ReadStruct(name);
                return new TypeRef(name, null, made, []);
            }

            word = name;
        }
        else if (word == "unsigned")
        {
            _reader.AcceptWord("int");
            word = "uint";
        }

        if (Symbols.Structs.TryGetValue(word, out var known))
        {
            return new TypeRef(word, null, known, []);
        }

        if (Symbols.Typedefs.TryGetValue(word, out var type))
        {
            return type;
        }

        if (word is "vector" or "matrix")
        {
            return new TypeRef(word, ReadTemplate(word == "matrix"), null, []);
        }

        if (_reader.Accept('<'))
        {
            _reader.Until('>');
            _reader.Expect('>');
        }

        return new TypeRef(word, NumericType.Find(word), null, []);
    }

    /// <summary>vector&lt;float, 3&gt; and matrix&lt;float, 4, 4&gt;; without the brackets four floats, or four rows of them.</summary>
    private NumericType ReadTemplate(bool matrix)
    {
        if (!_reader.Accept('<'))
        {
            return new NumericType(ScalarKind.Float, matrix ? 4 : 1, 4);
        }

        var scalar = NumericType.Find(_reader.ExpectWord("型の名前")) ?? throw _reader.Unexpected("数値の型");
        _reader.Expect(',');
        var rows = matrix ? ReadSize(',') : 1;
        var columns = ReadSize('>');
        return new NumericType(scalar.Kind, rows, columns);

        int ReadSize(char end)
        {
            var start = _reader.Current;
            var size = Size(_reader.Until(end));
            _reader.Expect(end);
            return size is >= 1 and <= 4 ? size : throw _reader.Fail(start, "型の大きさは1〜4です。");
        }
    }

    private FxStruct ReadStruct(string name)
    {
        var depth = 1;
        var members = 0L;
        long? numbers = 0;
        var place = _reader.Current;
        _reader.Expect('{');
        while (!_reader.Accept('}'))
        {
            if (_reader.Accept(';'))
            {
                continue;
            }

            ReadModifiers();
            var written = ReadType();
            var type = written.Struct;
            depth = Math.Max(depth, 1 + (type?.Depth ?? 0));
            do
            {
                _reader.ExpectWord("変数の名前");
                var count = 1 + (type?.Members ?? 0);
                int[] dimensions = [.. ReadDimensions(), .. written.Dimensions];
                foreach (var size in dimensions)
                {
                    count = type is null ? count : Math.Min(count * Math.Max(size, 1), FxStruct.MaxMembers + 1);
                }

                members += count;
                numbers = numbers + CountNumbers(written, dimensions) is { } sum ? Math.Min(sum, FxStruct.MaxNumbers + 1) : null;
                SkipSemantics();
            }
            while (_reader.Accept(','));

            _reader.Expect(';');
        }

        return depth > FxStruct.MaxDepth ? throw _reader.Fail(place, "構造体の入れ子が深すぎます。")
            : members > FxStruct.MaxMembers ? throw _reader.Fail(place, "構造体が大きすぎます。")
            : Symbols.Structs[name] = new FxStruct(name, depth, members, numbers);
    }

    /// <summary>At most <see cref="FxStruct.MaxNumbers"/> + 1; null when a size is not known.</summary>
    private static long? CountNumbers(TypeRef type, int[] dimensions) => dimensions.Aggregate(
        type.Struct is null ? type.Numeric?.Components ?? 1 : type.Struct.Numbers,
        (count, size) => count is null || size < 0 ? null : Math.Min(count.Value * Math.Max(size, 1), FxStruct.MaxNumbers + 1));

    /// <summary>": NAME" or ": register(c0)": those of functions and structs are for the compiler.</summary>
    private void SkipSemantics()
    {
        while (_reader.Accept(':'))
        {
            _reader.ExpectWord("セマンティクス");
            if (_reader.Current.Is('('))
            {
                _reader.SkipOne();
            }
        }
    }

    private int[] ReadDimensions()
    {
        var sizes = new List<int>();
        while (_reader.Accept('['))
        {
            var tokens = _reader.Until(']');
            sizes.Add(tokens.Count == 0 ? 0 : Size(tokens));
            _reader.Expect(']');
        }

        return [.. sizes];
    }

    /// <summary>-1 when it cannot be computed here.</summary>
    private int Size(ArraySegment<Token> tokens) =>
        Evaluate(tokens) is { Numbers: [>= 1 and <= 1 << 20 and var size] } ? (int)size : -1;

    private void ReadDeclaration()
    {
        var start = _reader.Current;
        var modifiers = ReadModifiers();
        var type = ReadType();
        if (_reader.Accept(';'))
        {
            return;
        }

        if (type.Name.Equals("stateblock", StringComparison.OrdinalIgnoreCase))
        {
            ReadStateBlock();
            Symbols.EffectOnly.Add((start.Start, _reader.EndOfLast));
            return;
        }

        if (_reader.Peek().Is('('))
        {
            SkipFunction();
            return;
        }

        do
        {
            ReadVariable(modifiers, type);
        }
        while (_reader.Accept(','));

        _reader.Expect(';');
        if (IsShader(type))
        {
            Symbols.EffectOnly.Add((start.Start, _reader.EndOfLast));
        }
    }

    private void SkipFunction()
    {
        _reader.ExpectWord("関数の名前");
        _reader.SkipOne();
        SkipSemantics();
        if (_reader.Current.Is('{'))
        {
            _reader.SkipOne();
        }
        else
        {
            _reader.Expect(';');
        }
    }

    private void ReadVariable(HashSet<string> modifiers, TypeRef type)
    {
        var place = _reader.Current;
        var name = _reader.ExpectWord("変数の名前");
        int[] dimensions = [.. ReadDimensions(), .. type.Dimensions];
        var semantic = "";
        var register = -1;
        Annotation[] annotations = [];
        while (true)
        {
            if (_reader.Accept(':'))
            {
                var word = _reader.ExpectWord("セマンティクス");
                if (!_reader.Accept('('))
                {
                    semantic = word;
                    continue;
                }

                foreach (var part in _reader.Until(')'))
                {
                    if (word.Equals("register", StringComparison.OrdinalIgnoreCase) && part.Text is ['s' or 'S', .. var digits] && int.TryParse(digits, out var number))
                    {
                        register = number;
                    }
                }

                _reader.Expect(')');
            }
            else if (_reader.Current.Is('<'))
            {
                annotations = ReadAnnotations();
            }
            else
            {
                break;
            }
        }

        if (type.IsSampler)
        {
            ReadSampler(name, dimensions, register);
        }
        else if (IsShader(type))
        {
            Symbols.ShaderVariables[name] = _reader.Accept('=') ? ReadShader(_reader.Until(',', ';'), place) : null;
        }
        else
        {
            var value = _reader.Accept('=') ? Evaluate(_reader.Until(',', ';')) : null;
            AddVariable(place, modifiers, type, name, dimensions, semantic, annotations, value);
        }
    }

    private void AddVariable(
        Token place, HashSet<string> modifiers, TypeRef type, string name, int[] dimensions, string semantic, Annotation[] annotations, FxValue? value)
    {
        var numeric = type.Numeric;
        var array = dimensions.Length > 0;
        var components = numeric?.Components ?? 1;
        if (type.Struct is not null)
        {
            // Before "[]" gets its size: a list of values is no longer than its text.
            _structNumbers += CountNumbers(type, dimensions) ?? throw _reader.Fail(place, $"構造体の変数「{name}」の大きさが、大きすぎるか読み取れません。");
            if (_structNumbers > FxStruct.MaxNumbers)
            {
                throw _reader.Fail(place, $"構造体の変数が、「{name}」までの合計で大きすぎます。");
            }
        }

        if (dimensions is [0, .. var inner])
        {
            // "float a[] = {...}": the values say how many.
            var one = inner.Aggregate((long)components, (product, size) => product * size);
            dimensions[0] = value is null || one <= 0 ? -1 : (int)((value.Numbers.Length + value.Strings.Length) / one);
        }

        var elements = dimensions.Contains(-1) ? -1 : dimensions.Aggregate(1L, (product, size) => Math.Min(product * size, int.MaxValue));
        var isStatic = modifiers.Contains("static");
        if (isStatic || modifiers.Contains("const"))
        {
            var constant = value is null || numeric is null || array ? value : Fit(value, numeric);
            if (constant is not null)
            {
                Symbols.Constants[name] = constant;
            }
            else
            {
                Symbols.Constants.Remove(name);
            }
        }

        if (isStatic)
        {
            return;
        }

        if (elements < 0)
        {
            throw _reader.Fail(place, $"配列「{name}」の大きさが分かりません。");
        }

        object? initial = null;
        if (value is { Strings.Length: > 0 })
        {
            initial = array ? value.Strings : string.Concat(value.Strings);
        }
        else if (value is not null && numeric is not null && components * elements <= int.MaxValue)
        {
            initial = value.ToObject(numeric.Kind, (int)(components * elements), array);
        }
        else if (value is not null && type.Struct is not null)
        {
            initial = value.ToObject(ScalarKind.Float, value.Numbers.Length, true);
        }

        var parameter = new FxParam
        {
            Type = type.Name,
            Name = name,
            Semantic = semantic,
            Annotations = annotations,
            Shared = modifiers.Contains("shared"),
            Default = initial,
            Rows = numeric?.Rows ?? 0,
            Columns = numeric?.Columns ?? 0,
            Elements = array ? (int)elements : 0,
            Dimensions = dimensions,
            File = _source.Files[place.File],
            Line = place.Line,
        };
        Params.Add(parameter);
        Symbols.Params[name] = parameter;
    }

    /// <summary>Makes a constant as long as its type, so that ".y" of "float2 a = 1" works.</summary>
    private static FxValue? Fit(FxValue value, NumericType type) =>
        value.Strings.Length > 0 ? value
        : value.Numbers.Length == type.Components || value.Numbers.Length == 1
            ? new FxValue(
                Enumerable.Range(0, type.Components).Select(i => value.Numbers[value.Numbers.Length == 1 ? 0 : i])
                    .Select(number => type.Kind == ScalarKind.Float ? number : type.Kind == ScalarKind.Bool ? (number != 0 ? 1 : 0) : Math.Truncate(number)).ToArray(),
                [],
                type.Kind != ScalarKind.Float)
            : null;

    private static bool IsShader(TypeRef type) =>
        type.Name.Equals("vertexshader", StringComparison.OrdinalIgnoreCase) || type.Name.Equals("pixelshader", StringComparison.OrdinalIgnoreCase);

    /// <summary>For places where a value the compiler can compute itself may stand: null when it is not computable here.</summary>
    private FxValue? Evaluate(ArraySegment<Token> tokens) => FxExpression.Evaluate(tokens, Symbols.Constants.GetValueOrDefault, out _);

    /// <summary>
    /// The source of the tokens on one line. Tokens that touch there touch here as well, because symbols are
    /// single characters: "==" is two of them.
    /// </summary>
    private string Text(ArraySegment<Token> tokens)
    {
        var text = new StringBuilder();
        var end = 0;
        foreach (var token in tokens)
        {
            if (text.Length > 0 && token.Start > end)
            {
                text.Append(' ');
            }

            text.Append(_source.Text, token.Start, token.Length);
            end = token.Start + token.Length;
        }

        return text.ToString();
    }

    private void Warn(Token place, string message) => Warnings.Add(new FxWarning(_source.Files[place.File], place.Line, message));
}
