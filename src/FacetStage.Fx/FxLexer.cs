using System.Text;

namespace FacetStage.Fx;

internal enum TokenKind { End, Word, Number, String, Symbol }

/// <summary>
/// One token of expanded effect source. <paramref name="Text"/> is the content for a string and the source text
/// for everything else; <paramref name="File"/> and <paramref name="Line"/> are the original place.
/// </summary>
internal readonly record struct Token(TokenKind Kind, string Text, int Start, int Length, int File, int Line)
{
    public bool Is(char symbol) => Kind == TokenKind.Symbol && Text[0] == symbol;

    /// <summary>The words of the effect language ignore case, those of HLSL do not.</summary>
    public bool IsWord(string word) => Kind == TokenKind.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Splits expanded source into tokens. Symbols are single characters.</summary>
internal static class FxLexer
{
    /// <summary>More than any real shader has, and little enough for every recursive step that follows.</summary>
    private const int MaxNesting = 256;

    /// <summary>
    /// Between two of ; { and }. The compiler needs stack for each part of a chain such as a + b + c, and time
    /// that grows with the square. The longest in ray-mmd has 378 tokens.
    /// </summary>
    private const int MaxStatement = 1 << 15;

    public static Token[] Read(ExpandedSource source)
    {
        var text = source.Text;
        var tokens = new List<Token>();
        var symbols = new string[128];
        var open = new Stack<Token>();
        var (file, line, lineStart) = (0, 1, true);
        var statement = 0;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\n')
            {
                line++;
                i++;
                lineStart = true;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '#' && lineStart)
            {
                var end = text.IndexOf('\n', i);
                end = end < 0 ? text.Length : end;
                ReadDirective(text.AsSpan(i, end - i), source.Files.Length, ref file, ref line);
                i = end;
                continue;
            }

            lineStart = false;
            var start = i;
            Token token;
            if (char.IsAsciiLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_'))
                {
                    i++;
                }

                token = new Token(TokenKind.Word, text[start..i], start, i - start, file, line);
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                i = EndOfNumber(text, i);
                token = new Token(TokenKind.Number, text[start..i], start, i - start, file, line);
            }
            else if (c == '"')
            {
                var content = ReadString(text, ref i) ?? throw new FxException(source.Files[file], line, "文字列が閉じられていません。");
                token = new Token(TokenKind.String, content, start, i - start, file, line);
            }
            else
            {
                i++;
                token = new Token(TokenKind.Symbol, c < 128 ? symbols[c] ??= c.ToString() : c.ToString(), start, 1, file, line);
                Match(token);
            }

            tokens.Add(token);
            statement = token.Is(';') || token.Is('{') || token.Is('}') ? 0 : statement + 1;
            if (statement > MaxStatement)
            {
                throw new FxException(source.Files[file], line, "1つの文が長すぎます。");
            }
        }

        if (open.TryPeek(out var unclosed))
        {
            throw new FxException(source.Files[unclosed.File], unclosed.Line, $"「{unclosed.Text}」が閉じられていません。");
        }

        tokens.Add(new Token(TokenKind.End, "", text.Length, 0, file, line));
        return [.. tokens];

        void Match(Token token)
        {
            if (token.Text[0] is '(' or '[' or '{')
            {
                open.Push(token);
                if (open.Count > MaxNesting)
                {
                    throw new FxException(source.Files[token.File], token.Line, "かっこの入れ子が深すぎます。");
                }
            }
            else if (token.Text[0] is ')' or ']' or '}')
            {
                var expected = token.Text[0] switch { ')' => '(', ']' => '[', _ => '{' };
                if (!open.TryPop(out var opening) || opening.Text[0] != expected)
                {
                    throw new FxException(source.Files[token.File], token.Line, $"「{token.Text}」に対応するかっこがありません。");
                }
            }
        }
    }

    /// <summary>#line N "name" gives the place of the next line. Anything else (#pragma) is for the compiler.</summary>
    private static void ReadDirective(ReadOnlySpan<char> directive, int fileCount, ref int file, ref int line)
    {
        directive = directive[1..].Trim();
        if (!directive.StartsWith("line"))
        {
            return;
        }

        directive = directive[4..].Trim();
        var digits = directive.IndexOfAnyExceptInRange('0', '9');
        if (!int.TryParse(digits < 0 ? directive : directive[..digits], out var number))
        {
            return;
        }

        // The line break after the directive counts too.
        line = number - 1;
        var name = digits < 0 ? default : directive[digits..].Trim().Trim('"');
        if (name.StartsWith(FxPreprocessor.FilePrefix) && int.TryParse(name[FxPreprocessor.FilePrefix.Length..], out var index) && index >= 0 && index < fileCount)
        {
            file = index;
        }
    }

    private static int EndOfNumber(string text, int i)
    {
        var start = i;
        var hex = text.AsSpan(i).StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        while (i < text.Length)
        {
            var c = text[i];
            var sign = !hex && i > start && c is '+' or '-' && text[i - 1] is 'e' or 'E';
            if (!char.IsAsciiLetterOrDigit(c) && c != '.' && !sign)
            {
                break;
            }

            i++;
        }

        return i;
    }

    /// <summary>Null when the line or the file ends first. Escapes mean the same as in D3DX (checked with fx_2_0).</summary>
    private static string? ReadString(string text, ref int i)
    {
        var content = new StringBuilder();
        for (i++; i < text.Length && text[i] != '\n'; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                i++;
                return content.ToString();
            }

            if (c == '\\' && i + 1 < text.Length && text[i + 1] != '\n')
            {
                c = text[++i] switch
                {
                    'a' => '\a', 'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t', 'v' => '\v',
                    var other => other,
                };
            }

            content.Append(c);
        }

        return null;
    }
}
