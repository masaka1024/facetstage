using System.Globalization;

namespace FacetStage.Formats;

/// <summary>What a .x file is made of. Separators, comments and GUIDs are left out.</summary>
internal enum XToken
{
    End, Open, Close,
    /// <summary>A word that can be a type or a name.</summary>
    Name,
    Number,
    /// <summary>A string in quotes.</summary>
    Text,
}

/// <summary>
/// A word, string or number in eight bytes, because a file can have millions: where its characters are, or with a negative
/// <see cref="Length"/> the number itself.
/// </summary>
internal readonly record struct XItem(int Start, int Length)
{
    private const int IsInt = -1;
    private const int IsFloat = -2;
    private const int IsTemplate = -3;

    /// <summary>The word that begins a template, which has a token of its own in binary files.</summary>
    public static XItem Template { get; } = new(0, IsTemplate);

    public static XItem From(int value) => new(value, IsInt);

    public static XItem From(float value) => new(BitConverter.SingleToInt32Bits(value), IsFloat);

    public int? Int => Length == IsInt ? Start : null;

    public float? Float => Length switch
    {
        IsInt => Start,
        IsFloat => BitConverter.Int32BitsToSingle(Start),
        _ => null,
    };

    public string? Word => Length switch
    {
        IsInt or IsFloat => Float!.Value.ToString(CultureInfo.InvariantCulture),
        IsTemplate => "template",
        _ => null,
    };
}

/// <summary>Reads the tokens of a .x file one after the other, whichever form it has.</summary>
internal abstract class XTokens
{
    /// <summary>The word, string or number of the last token.</summary>
    public XItem Item { get; protected set; }

    public static FormatException Error(string reason) => new($"X: {reason}。");

    public abstract XToken Next();

    /// <summary>The characters of an item that is not a number.</summary>
    protected abstract string Characters(XItem item);

    /// <summary>A name from its first to its last word; null when something other than spaces stands between them.</summary>
    public abstract string? Name(XItem first, XItem last);

    /// <summary>Goes on behind the end of a template, whose name was the last token.</summary>
    public abstract void SkipTemplate();

    public string Text(XItem item) => item.Word ?? Characters(item);

    /// <summary>For messages: not the megabytes a damaged file may have there.</summary>
    public string Short(XItem item) => Short(Text(item.Length > 200 ? item with { Length = 200 } : item));

    public static string Short(string text) => text.Length > 60 ? text[..60] + "…" : text;

    public virtual float? Float(XItem item) => item.Float;

    public virtual int? Int(XItem item) => item.Int;
}

/// <summary>The text form.</summary>
internal sealed class XTextTokens(string text, int start) : XTokens
{
    private int _position = start;

    public override XToken Next()
    {
        while (_position < text.Length)
        {
            var c = text[_position];
            if (char.IsWhiteSpace(c) || c is ';' or ',' or '\0')
            {
                _position++;
            }
            else if (c == '#' || (c == '/' && _position + 1 < text.Length && text[_position + 1] == '/'))
            {
                var end = text.IndexOf('\n', _position);
                _position = end < 0 ? text.Length : end + 1;
            }
            else if (c == '<')
            {
                _position++;
                SkipPast('>', "GUID");
            }
            else if (c == '"')
            {
                var first = ++_position;
                SkipPast('"', "文字列");
                Item = new XItem(first, _position - 1 - first);
                return XToken.Text;
            }
            else if (c is '{' or '}')
            {
                _position++;
                return c == '{' ? XToken.Open : XToken.Close;
            }
            else
            {
                // '#' inside a word belongs to it, as in the "1.#QNAN" some exporters write.
                var first = _position;
                while (_position < text.Length && !char.IsWhiteSpace(text[_position]) && text[_position] is not (';' or ',' or '{' or '}' or '"' or '<'))
                {
                    _position++;
                }

                Item = new XItem(first, _position - first);
                return char.IsLetter(c) || c == '_' ? XToken.Name : XToken.Number;
            }
        }

        return XToken.End;
    }

    protected override string Characters(XItem item) => text.Substring(item.Start, item.Length);

    public override string? Name(XItem first, XItem last)
    {
        var name = text.AsSpan(first.Start, last.Start + last.Length - first.Start);
        return name.IndexOfAny(";,<\"\r\n") < 0 ? name.ToString() : null;
    }

    public override void SkipTemplate() => SkipPast('}', "template");

    public override float? Float(XItem item)
    {
        var word = text.AsSpan(item.Start, item.Length);
        if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        // "1.#QNAN0" and "-1.#IND00" are how old exporters print invalid numbers.
        return word.Contains(".#", StringComparison.Ordinal) ? 0 : null;
    }

    public override int? Int(XItem item) =>
        int.TryParse(text.AsSpan(item.Start, item.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private void SkipPast(char end, string what)
    {
        var found = text.IndexOf(end, _position);
        _position = found >= 0 ? found + 1 : throw Error($"{what}が閉じていません");
    }
}
