using System.Globalization;

namespace FacetStage.Fx;

/// <summary>A computed value: numbers (several for vectors, matrices and arrays) or strings.</summary>
/// <param name="Integer">Whether the numbers are integers, whose division drops the remainder.</param>
internal sealed record FxValue(double[] Numbers, string[] Strings, bool Integer)
{
    public static FxValue Number(double value, bool integer = false) => new([value], [], integer);

    /// <summary>
    /// As the public model shows it: exactly <paramref name="count"/> numbers of the type, a scalar for a single
    /// one that is not an array. Null when the number of values does not fit.
    /// </summary>
    public object? ToObject(ScalarKind kind, int count, bool array)
    {
        // One number fills a whole vector, as in HLSL.
        var numbers = Numbers.Length == 1 && count > 1 && !array ? Enumerable.Repeat(Numbers[0], count).ToArray() : Numbers;
        if (Strings.Length > 0 || numbers.Length != count)
        {
            return null;
        }

        return kind switch
        {
            ScalarKind.Float => Shape(numbers, number => (float)number),
            ScalarKind.Bool => Shape(numbers, number => number != 0),
            _ => Shape(numbers, number => unchecked((int)(long)Math.Clamp(number, int.MinValue, uint.MaxValue))),
        };

        object Shape<T>(double[] values, Func<double, T> convert) where T : notnull =>
            array || count != 1 ? Array.ConvertAll(values, value => convert(value)) : convert(values[0]);
    }
}

/// <summary>
/// Computes the constant expressions of effect files: numbers, strings, vectors, lists, names of constants and
/// + - * / % | &amp;. The recursion is as deep as the brackets, which the lexer limits.
/// </summary>
internal sealed class FxExpression
{
    private const int MaxNumbers = 1 << 18;

    private readonly ArraySegment<Token> _tokens;
    private readonly Func<string, FxValue?> _names;
    private int _position;

    private FxExpression(ArraySegment<Token> tokens, Func<string, FxValue?> names)
    {
        _tokens = tokens;
        _names = names;
    }

    /// <summary>Set when a number does not fit into any type of the effect language.</summary>
    private bool TooLarge { get; set; }

    /// <summary>Null when this is something that cannot be computed here.</summary>
    public static FxValue? Evaluate(ArraySegment<Token> tokens, Func<string, FxValue?> names, out bool tooLarge)
    {
        var expression = new FxExpression(tokens, names);
        var value = expression.Sum();
        tooLarge = expression.TooLarge;
        return expression._position == tokens.Count && !tooLarge ? value : null;
    }

    private Token Current => _position < _tokens.Count ? _tokens[_position] : default;

    private bool At(char symbol) => _position < _tokens.Count && Current.Is(symbol);

    private bool Accept(char symbol)
    {
        if (!At(symbol))
        {
            return false;
        }

        _position++;
        return true;
    }

    private FxValue? Sum()
    {
        var left = Product();
        while (left is not null && (At('+') || At('-') || At('|') || At('&')))
        {
            var symbol = _tokens[_position++].Text[0];
            left = Combine(left, Product(), symbol);
        }

        return left;
    }

    private FxValue? Product()
    {
        var left = Signed();
        while (left is not null && (At('*') || At('/') || At('%')))
        {
            var symbol = _tokens[_position++].Text[0];
            left = Combine(left, Signed(), symbol);
        }

        return left;
    }

    private FxValue? Signed()
    {
        var negative = false;
        while (At('-') || At('+'))
        {
            negative ^= _tokens[_position++].Is('-');
        }

        var value = Member();
        return negative && value is not null
            ? value.Strings.Length > 0 ? null : value with { Numbers = Array.ConvertAll(value.Numbers, number => -number) }
            : value;
    }

    /// <summary>A value with .xyz behind it. Indexing is left to the compiler, as the element size is not known here.</summary>
    private FxValue? Member()
    {
        var value = Primary();
        while (value is not null && At('.'))
        {
            _position++;
            var name = Current.Kind == TokenKind.Word ? _tokens[_position++].Text : "";
            var numbers = new List<double>();
            foreach (var letter in name)
            {
                var component = Math.Max("xyzw".IndexOf(letter), "rgba".IndexOf(letter));
                if (component < 0 || component >= value.Numbers.Length)
                {
                    return null;
                }

                numbers.Add(value.Numbers[component]);
            }

            value = numbers.Count is >= 1 and <= 4 ? value with { Numbers = [.. numbers] } : null;
        }

        return value;
    }

    private FxValue? Primary()
    {
        if (_position >= _tokens.Count)
        {
            return null;
        }

        var token = _tokens[_position++];
        switch (token.Kind)
        {
            case TokenKind.Number:
                return Number(token.Text);
            case TokenKind.String:
                var text = token.Text;
                if (Current.Kind == TokenKind.String)
                {
                    var parts = new List<string> { text };
                    while (Current.Kind == TokenKind.String)
                    {
                        parts.Add(_tokens[_position++].Text);
                    }

                    text = string.Concat(parts);
                }

                return new FxValue([], [text], false);
            case TokenKind.Symbol when token.Is('{'):
                return List('}');
            case TokenKind.Symbol when token.Is('('):
                if (Current.Kind == TokenKind.Word && NumericType.Find(Current.Text) is { } cast && _position + 1 < _tokens.Count && _tokens[_position + 1].Is(')'))
                {
                    _position += 2;
                    return Convert(Member(), cast, true);
                }

                var inner = Sum();
                return Accept(')') ? inner : null;
            case TokenKind.Word:
                if (NumericType.Find(token.Text) is { } type)
                {
                    return Accept('(') ? Convert(List(')'), type, false) : null;
                }

                return token.Text.ToUpperInvariant() switch
                {
                    "TRUE" => FxValue.Number(1, true),
                    "FALSE" => FxValue.Number(0, true),
                    _ => _names(token.Text),
                };
            default:
                return null;
        }
    }

    /// <summary>The rest of "{a, b}" or "(a, b)". A comma may stand at the end.</summary>
    private FxValue? List(char end)
    {
        var numbers = new List<double>();
        var strings = new List<string>();
        var integer = true;
        while (!Accept(end))
        {
            if (Sum() is not { } item)
            {
                return null;
            }

            numbers.AddRange(item.Numbers);
            strings.AddRange(item.Strings);
            integer &= item.Integer;
            if (numbers.Count > MaxNumbers || strings.Count > MaxNumbers || (!Accept(',') && !At(end)))
            {
                return null;
            }
        }

        return new FxValue([.. numbers], [.. strings], integer);
    }

    private static FxValue? Convert(FxValue? value, NumericType type, bool mayShorten)
    {
        if (value is null || value.Strings.Length > 0)
        {
            return null;
        }

        var numbers = value.Numbers;
        if (numbers.Length == 1)
        {
            numbers = Enumerable.Repeat(numbers[0], type.Components).ToArray();
        }
        else if (numbers.Length < type.Components || (numbers.Length > type.Components && !mayShorten))
        {
            return null;
        }

        return new FxValue(
            Array.ConvertAll(numbers[..type.Components], number => type.Kind switch
            {
                ScalarKind.Float => number,
                ScalarKind.Bool => number != 0 ? 1 : 0,
                _ => Math.Truncate(number),
            }),
            [],
            type.Kind != ScalarKind.Float);
    }

    private static FxValue? Combine(FxValue left, FxValue? right, char symbol)
    {
        if (right is null || left.Numbers.Length == 0 || right.Numbers.Length == 0)
        {
            return null;
        }

        var integer = left.Integer && right.Integer;
        var (a, b) = (left.Numbers, right.Numbers);
        if (a.Length != b.Length && a.Length != 1 && b.Length != 1)
        {
            return null;
        }

        var result = new double[Math.Max(a.Length, b.Length)];
        for (var i = 0; i < result.Length; i++)
        {
            var (x, y) = (a[a.Length == 1 ? 0 : i], b[b.Length == 1 ? 0 : i]);
            if (integer && y == 0 && symbol is '/' or '%')
            {
                return null;
            }

            result[i] = symbol switch
            {
                '+' => x + y,
                '-' => x - y,
                '*' => x * y,
                '/' => integer ? Math.Truncate(x / y) : x / y,
                '%' => x % y,
                '|' => (long)x | (long)y,
                _ => (long)x & (long)y,
            };
        }

        return new FxValue(result, [], integer);
    }

    private FxValue? Number(string text)
    {
        double value;
        var integer = true;
        var digits = text.TrimEnd('u', 'U', 'l', 'L');
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!ulong.TryParse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits))
            {
                TooLarge |= digits.Length > 2 && digits.Skip(2).All(char.IsAsciiHexDigit);
                return null;
            }

            value = bits;
        }
        else if (digits.All(char.IsAsciiDigit))
        {
            // A leading zero means octal.
            value = digits.Length > 1 && digits[0] == '0' && digits.All(digit => digit < '8')
                ? digits.Aggregate(0.0, (sum, digit) => (sum * 8) + (digit - '0'))
                : double.Parse(digits, CultureInfo.InvariantCulture);
        }
        else
        {
            integer = false;
            if (!double.TryParse(text.TrimEnd('f', 'F', 'h', 'H', 'l', 'L'), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return null;
            }
        }

        if (value > (integer ? uint.MaxValue : float.MaxValue))
        {
            TooLarge = true;
            return null;
        }

        return FxValue.Number(value, integer);
    }
}
