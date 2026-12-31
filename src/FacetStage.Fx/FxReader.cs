namespace FacetStage.Fx;

/// <summary>Walks over tokens. Brackets are known to match, because the lexer checked them.</summary>
internal sealed class FxReader(Token[] tokens, string[] files)
{
    private int _position;

    public Token Current => tokens[_position];

    public bool AtEnd => Current.Kind == TokenKind.End;

    /// <summary>The end of the last token that was read, as a position in the source.</summary>
    public int EndOfLast => _position == 0 ? 0 : tokens[_position - 1].Start + tokens[_position - 1].Length;

    public Token Peek(int ahead = 1) => tokens[Math.Min(_position + ahead, tokens.Length - 1)];

    public Token Next() => AtEnd ? throw Fail(Current, "ファイルが途中で終わっています。") : tokens[_position++];

    public bool Accept(char symbol)
    {
        if (!Current.Is(symbol))
        {
            return false;
        }

        _position++;
        return true;
    }

    public bool AcceptWord(string word)
    {
        if (!Current.IsWord(word))
        {
            return false;
        }

        _position++;
        return true;
    }

    public void Expect(char symbol)
    {
        if (!Accept(symbol))
        {
            throw Unexpected($"「{symbol}」");
        }
    }

    public string ExpectWord(string what) => Current.Kind == TokenKind.Word ? tokens[_position++].Text : throw Unexpected(what);

    /// <summary>The tokens up to one of the symbols outside brackets, which is not read.</summary>
    public ArraySegment<Token> Until(char end, char otherEnd = '\0')
    {
        var start = _position;
        while (!Current.Is(end) && !Current.Is(otherEnd))
        {
            if (AtEnd || Current.Is(')') || Current.Is(']') || Current.Is('}'))
            {
                throw Unexpected($"「{end}」");
            }

            SkipOne();
        }

        return new ArraySegment<Token>(tokens, start, _position - start);
    }

    /// <summary>Reads one token, or a bracket with everything in it.</summary>
    public void SkipOne()
    {
        var depth = 0;
        do
        {
            var token = Next();
            depth += token.Is('(') || token.Is('[') || token.Is('{') ? 1 : token.Is(')') || token.Is(']') || token.Is('}') ? -1 : 0;
        }
        while (depth > 0);
    }

    public FxException Unexpected(string wanted) =>
        Fail(Current, AtEnd ? $"{wanted}が必要ですが、ファイルが終わっています。" : $"「{Current.Text}」の所には{wanted}が必要です。");

    public FxException Fail(Token token, string reason) => new(files[token.File], token.Line, reason);
}
