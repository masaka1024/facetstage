namespace FacetStage.Fx;

/// <summary>Techniques, passes, annotations and samplers.</summary>
internal sealed partial class FxParser
{
    /// <summary>What sampler_state blocks name as their texture.</summary>
    private readonly List<Token> _textureNames = [];

    private void ReadTechnique()
    {
        var start = _reader.Next();
        var name = _reader.Current.Kind == TokenKind.Word ? _reader.Next().Text : "";
        var annotations = _reader.Current.Is('<') ? ReadAnnotations() : [];
        if (!start.IsWord("technique"))
        {
            Warn(start, $"「{start.Text}」はDirectX 9では使えないため、読み飛ばします。");
            if (_reader.Current.Is('{'))
            {
                _reader.SkipOne();
            }

            Symbols.EffectOnly.Add((start.Start, _reader.EndOfLast));
            return;
        }

        var passes = new List<FxPass>();

        // "technique Name;" without a body means the same as an empty one.
        if (!_reader.Accept(';'))
        {
            _reader.Expect('{');
            while (!_reader.Accept('}'))
            {
                if (!_reader.Accept(';'))
                {
                    passes.Add(ReadPass());
                }
            }
        }

        Techniques.Add(new FxTechnique { Name = name, Annotations = annotations, Passes = [.. passes] });
        Symbols.EffectOnly.Add((start.Start, _reader.EndOfLast));
    }

    private FxPass ReadPass()
    {
        var start = _reader.Current;
        if (!_reader.AcceptWord("pass"))
        {
            throw _reader.Unexpected("「pass」");
        }

        var name = _reader.Current.Kind == TokenKind.Word ? _reader.Next().Text : "";
        var annotations = _reader.Current.Is('<') ? ReadAnnotations() : [];
        var states = ReadStates();
        return new FxPass
        {
            Name = name,
            Annotations = annotations,
            VertexShader = states.Vertex?.Call,
            PixelShader = states.Pixel?.Call,
            RenderStates = new RenderStateBlock([.. states.Settings]),
            File = _source.Files[start.File],
            Line = start.Line,
        };
    }

    /// <summary>"Name = stateblock_state { ... };" after the word stateblock. Anything else there means nothing and is left out.</summary>
    private void ReadStateBlock()
    {
        var name = _reader.ExpectWord("変数の名前");
        if (_reader.Accept('=') && _reader.AcceptWord("stateblock_state"))
        {
            Symbols.StateBlocks[name] = ReadStates();
        }

        _reader.Until(';');
        _reader.Expect(';');
    }

    private PassStates ReadStates()
    {
        var states = new PassStates();
        _reader.Expect('{');
        while (!_reader.Accept('}'))
        {
            if (_reader.Accept(';'))
            {
                continue;
            }

            var (place, state, index) = ReadStateName();
            var value = _reader.Until(';');
            _reader.Expect(';');
            if (state.Equals("VertexShader", StringComparison.OrdinalIgnoreCase) && index is null)
            {
                states.Vertex = new ShaderSetting(ReadShader(value, place));
            }
            else if (state.Equals("PixelShader", StringComparison.OrdinalIgnoreCase) && index is null)
            {
                states.Pixel = new ShaderSetting(ReadShader(value, place));
            }
            else if (state.Equals("StateBlock", StringComparison.OrdinalIgnoreCase) && index is null)
            {
                if (Unwrap(value) is [{ Kind: TokenKind.Word, Text: var block }] && Symbols.StateBlocks.TryGetValue(block, out var known))
                {
                    states.Set(known);
                }
                else
                {
                    Warn(place, $"状態「StateBlock」の値「{Text(value)}」が分かりません。無視します。");
                }
            }
            else if (index is not null || RenderStateTable.Find(state) is not { } definition)
            {
                if (!RenderStateTable.HasNoEffect(state))
                {
                    Warn(place, $"状態「{state}{(index is null ? "" : $"[{index}]")}」には対応していません。無視します。");
                }
            }
            else if (ReadState(definition, value, place) is { } setting)
            {
                states.Set(setting);
            }
        }

        return states;
    }

    private (Token Place, string Name, string? Index) ReadStateName()
    {
        var place = _reader.Current;
        var name = _reader.ExpectWord("状態の名前");
        string? index = null;
        if (_reader.Accept('['))
        {
            index = Text(_reader.Until(']'));
            _reader.Expect(']');
        }

        _reader.Expect('=');
        return (place, name, index);
    }

    private RenderStateSetting? ReadState(RenderStateDefinition definition, ArraySegment<Token> tokens, Token place)
    {
        var inner = Unwrap(tokens);
        if (inner is [{ Kind: TokenKind.Word, Text: var name }] && definition.Value(name) is null
            && Symbols.FindParam(name, message => Warn(place, message)) is { Elements: 0, Default: not string } parameter && parameter.Rows * parameter.Columns == 1)
        {
            // The value is whatever the parameter is when the pass is drawn.
            var initial = parameter.Default is null ? 0 : Convert.ToDouble(parameter.Default, System.Globalization.CultureInfo.InvariantCulture);
            return new RenderStateSetting(definition.Name, initial, parameter.Name);
        }

        var value = StateValue(tokens, definition.Value, place);
        if (value is not { Numbers: [var number] } || !definition.Accepts(number))
        {
            Warn(place, $"状態「{definition.Name}」の値「{Text(tokens)}」が分かりません。無視します。");
            return null;
        }

        return new RenderStateSetting(definition.Name, number);
    }

    private FxValue? StateValue(ArraySegment<Token> tokens, Func<string, double?> words, Token place)
    {
        var value = FxExpression.Evaluate(
            tokens, name => words(name) is { } number ? FxValue.Number(number, true) : Symbols.Constants.GetValueOrDefault(name), out var tooLarge);
        return tooLarge ? throw _reader.Fail(place, $"数「{Text(tokens)}」が大きすぎます。") : value;
    }

    /// <summary>The value without the &lt; &gt; or ( ) that may stand around a name.</summary>
    private static ArraySegment<Token> Unwrap(ArraySegment<Token> tokens)
    {
        while (tokens.Count > 2 && ((tokens[0].Is('<') && tokens[^1].Is('>')) || (tokens[0].Is('(') && tokens[^1].Is(')') && Closes(tokens))))
        {
            tokens = tokens[1..^1];
        }

        return tokens;

        static bool Closes(ArraySegment<Token> tokens)
        {
            var depth = 0;
            for (var i = 0; i < tokens.Count - 1; i++)
            {
                depth += tokens[i].Is('(') ? 1 : tokens[i].Is(')') ? -1 : 0;
                if (depth == 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    private ShaderCall? ReadShader(ArraySegment<Token> tokens, Token place)
    {
        tokens = Unwrap(tokens);
        if (tokens is [{ Kind: TokenKind.Number, Text: "0" }] || (tokens.Count == 1 && tokens[0].IsWord("NULL")))
        {
            return null;
        }

        if (tokens.Count >= 5 && tokens[0].IsWord("compile") && tokens[1].Kind == TokenKind.Word && tokens[2].Kind == TokenKind.Word && tokens[3].Is('(') && tokens[^1].Is(')'))
        {
            return new ShaderCall(tokens[1].Text, tokens[2].Text, Split(tokens[4..^1]), place.File, place.Line);
        }

        if (tokens is [{ Kind: TokenKind.Word, Text: var name }] && Symbols.ShaderVariables.TryGetValue(name, out var variable))
        {
            return variable;
        }

        var problem = tokens.Count > 0 && tokens[0].IsWord("asm")
            ? "アセンブリ言語のシェーダーには対応していません。"
            : $"シェーダーの指定「{Text(tokens)}」が分かりません。";
        return new ShaderCall("", "", [], place.File, place.Line, problem);
    }

    /// <summary>Splits arguments at the commas outside brackets.</summary>
    private string[] Split(ArraySegment<Token> tokens)
    {
        var parts = new List<string>();
        var (depth, start) = (0, 0);
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            depth += token.Is('(') || token.Is('[') || token.Is('{') ? 1 : token.Is(')') || token.Is(']') || token.Is('}') ? -1 : 0;
            if (depth == 0 && token.Is(','))
            {
                parts.Add(Text(tokens[start..i]));
                start = i + 1;
            }
        }

        if (tokens.Count > 0)
        {
            parts.Add(Text(tokens[start..]));
        }

        return [.. parts];
    }

    private Annotation[] ReadAnnotations()
    {
        var annotations = new List<Annotation>();
        _reader.Expect('<');
        while (!_reader.Accept('>'))
        {
            if (_reader.Accept(';'))
            {
                continue;
            }

            ReadModifiers();
            var type = ReadType();
            var place = _reader.Current;
            var name = _reader.ExpectWord("注釈の名前");
            int[] dimensions = [.. ReadDimensions(), .. type.Dimensions];
            _reader.Expect('=');
            var tokens = _reader.Until(';', '>');
            var value = FxExpression.Evaluate(tokens, Symbols.Constants.GetValueOrDefault, out var tooLarge);
            if (tooLarge)
            {
                throw _reader.Fail(place, $"数「{Text(tokens)}」が大きすぎます。");
            }

            annotations.Add(new Annotation(type.Name, name, AnnotationValue(type, dimensions, value)
                ?? throw _reader.Fail(place, $"注釈「{name}」の値「{Text(tokens)}」が分かりません。")));
        }

        return [.. annotations];
    }

    private static object? AnnotationValue(TypeRef type, int[] dimensions, FxValue? value)
    {
        if (value is null)
        {
            return null;
        }

        var array = dimensions.Length > 0;
        if (value.Strings.Length > 0)
        {
            return array ? value.Strings : value is { Strings: [var text], Numbers.Length: 0 } ? text : null;
        }

        var kind = type.Numeric?.Kind ?? ScalarKind.Float;
        if (array)
        {
            return value.ToObject(kind, value.Numbers.Length, true);
        }

        return value.ToObject(kind, type.Numeric?.Components ?? value.Numbers.Length, false);
    }

    private void ReadSampler(string name, int[] dimensions, int register)
    {
        var count = 1;
        var blocks = new List<FxSampler>();
        if (_reader.Current.Is('{'))
        {
            // The short form "sampler S { ... };".
            blocks.Add(ReadSamplerStates());
        }
        else if (_reader.Accept('='))
        {
            var list = _reader.Accept('{');
            do
            {
                if (list && _reader.Current.Is('}'))
                {
                    break;
                }

                blocks.Add(_reader.AcceptWord("sampler_state") ? ReadSamplerStates() : ReadOtherSampler());
            }
            while (list && _reader.Accept(','));

            if (list)
            {
                _reader.Expect('}');
            }
        }

        if (dimensions.Length > 0)
        {
            var place = _reader.Current;
            count = dimensions[0] == 0 ? blocks.Count : dimensions[0];
            if (dimensions.Length > 1 || count is < 1 or > 256)
            {
                throw _reader.Fail(place, $"サンプラーの配列「{name}」の大きさが正しくありません。");
            }
        }

        for (var i = 0; i < count; i++)
        {
            var block = i < blocks.Count ? blocks[i] : null;
            Samplers.Add(new FxSampler
            {
                Name = dimensions.Length > 0 ? $"{name}[{i}]" : name,
                Texture = block?.Texture,
                States = block?.States ?? SamplerStates.Default,
                Said = block?.Said ?? SamplerParts.None,
                HasStates = block?.HasStates ?? false,
                Register = register < 0 ? block?.Register ?? -1 : register + i,
            });
        }
    }

    /// <summary>"static sampler X = S" and "= S[1]": only another name, for which the shader compiler finds the sampler itself.</summary>
    private FxSampler ReadOtherSampler()
    {
        var place = _reader.Current;
        if (place.Kind != TokenKind.Word)
        {
            throw _reader.Unexpected("「sampler_state」");
        }

        var name = _reader.Next().Text;
        if (_reader.Accept('['))
        {
            name += $"[{Text(_reader.Until(']'))}]";
            _reader.Expect(']');
        }

        return Samplers.Find(sampler => sampler.Name == name) ?? throw _reader.Fail(place, $"サンプラー「{name}」がありません。");
    }

    /// <summary>The braces and what is in them. The name is added later.</summary>
    private FxSampler ReadSamplerStates()
    {
        string? texture = null;
        var states = SamplerStates.Default;
        var said = SamplerParts.None;
        _reader.Expect('{');
        while (!_reader.Accept('}'))
        {
            if (_reader.Accept(';'))
            {
                continue;
            }

            var (place, state, index) = ReadStateName();
            var tokens = _reader.Until(';');
            _reader.Expect(';');
            if (index is null && state.Equals("Texture", StringComparison.OrdinalIgnoreCase))
            {
                texture = Unwrap(tokens) switch
                {
                    [{ Kind: TokenKind.Word } name] when name.IsWord("NULL") => null,
                    [{ Kind: TokenKind.Word } name] => Texture(name),
                    _ => throw _reader.Fail(place, $"テクスチャの指定「{Text(tokens)}」が分かりません。"),
                };
            }
            else if (index is not null || SamplerStateTable.Find(state) is not { } definition)
            {
                Warn(place, $"サンプラーの状態「{state}」には対応していません。無視します。");
            }
            else if (StateValue(tokens, definition.Value, place) is { Numbers.Length: > 0 } value && definition.Set(states, value.Numbers) is { } changed)
            {
                states = changed;
                said |= Enum.Parse<SamplerParts>(definition.Name, ignoreCase: true);
            }
            else
            {
                Warn(place, $"サンプラーの状態「{state}」の値「{Text(tokens)}」が分かりません。無視します。");
            }
        }

        return new FxSampler { Name = "", Texture = texture, States = states, Said = said, HasStates = true };

        string Texture(Token name)
        {
            _textureNames.Add(name);
            return name.Text;
        }
    }

    /// <summary>Gives the samplers the names of their textures as they are declared, which may be further down.</summary>
    private void ResolveTextures()
    {
        var names = new Dictionary<string, string>();
        foreach (var token in _textureNames)
        {
            if (!names.ContainsKey(token.Text))
            {
                var warned = false;
                var parameter = Symbols.FindParam(token.Text, message =>
                {
                    warned = true;
                    Warn(token, message);
                });
                if (parameter is null && !warned)
                {
                    Warn(token, $"テクスチャ「{token.Text}」がありません。");
                }

                names.Add(token.Text, parameter?.Name ?? token.Text);
            }
        }

        for (var i = 0; i < Samplers.Count; i++)
        {
            if (Samplers[i].Texture is { } name)
            {
                Samplers[i] = Samplers[i] with { Texture = names[name] };
            }
        }
    }
}
