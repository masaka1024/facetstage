namespace FacetStage.Fx;

/// <summary>
/// Works out, before the compiler expands macros, about how much text would come out and how deep calls would be
/// nested. The compiler has no limit for either and would fill the memory or overflow its stack. The result is
/// rather too large than too small: all branches of #if count, and of several definitions the largest.
/// <para>
/// A macro can also be given to another one that calls it: "#define LIST(X) X(a) X(b)" with "LIST(Declare)". Such
/// calls count as if the largest macro given anywhere were meant. If the macro given away calls its own parameter
/// as well, the compiler may never come to an end, so that is refused. Not seen are names put together with ##.
/// </para>
/// </summary>
internal sealed class MacroEstimate
{
    /// <summary>In characters. The largest file of ray-mmd comes to 206,313, a fortieth.</summary>
    public const long MaxSize = 8 << 20;

    /// <summary>Brackets and macro calls inside each other; 16 in ray-mmd.</summary>
    public const int MaxNesting = 1000;

    /// <summary>Macros that consist of other macros, one after the other.</summary>
    private const int MaxChain = 256;

    /// <summary>Macros that lead back to each other, met while one macro is measured.</summary>
    private const int MaxCircles = 1000;

    private readonly Dictionary<string, Macro> _macros = [];
    private readonly List<Text> _texts = [];

    /// <summary>Words without a bracket behind them: macros among them may be called elsewhere.</summary>
    private readonly HashSet<string> _given = [];

    /// <summary>The files the compiler is in the middle of, each inside the one before.</summary>
    private readonly Stack<Text> _open = new();

    /// <summary>What the files it has left came to; macros defined later do not change that any more.</summary>
    private double _closed;

    private Measure? _largestGiven;
    private int _busy;
    private int _circles;

    /// <summary>How many pieces of text it has gone through: the work done so far.</summary>
    internal long Steps { get; private set; }

    private enum Kind { Word, Open, Close, Comma, OpenOther, CloseOther, Other, If, Else, EndIf, LineEnd }

    private readonly record struct Piece(Kind Kind, string Word, int Length, int Line);

    /// <summary>One bracket that is open, or one call of a macro. Never changes, so #if can return to an earlier one.</summary>
    /// <param name="Factor">How often what stands here appears in the end.</param>
    private sealed record Level(Level? Outer, Macro? Macro, int Argument, double Factor, int Depth)
    {
        /// <summary>Whether this is part of an argument of a macro.</summary>
        public bool InCall { get; init; } = Macro is not null || Outer is { InCall: true };

        /// <summary>Whether it is one of a macro that calls its parameter.</summary>
        public bool InCaller { get; init; } = Macro?.Measure is { CallsParameter: true } || Outer is { InCaller: true };
    }

    private sealed record Definition(string[]? Parameters, Piece[] Body);

    private sealed class Macro
    {
        public List<Definition> Definitions { get; } = [];

        /// <summary>Null until it is needed, and again when there are new macros.</summary>
        public Measure? Measure { get; set; }

        public bool Busy { get; set; }
    }

    /// <summary>What one use of a macro comes to.</summary>
    private sealed class Measure
    {
        public bool TakesArguments { get; set; }

        public double Size { get; set; }

        /// <summary>For each parameter, how often it appears.</summary>
        public double[] Uses { get; set; } = [];

        /// <summary>For each parameter, how deep in brackets it appears.</summary>
        public int[] Depths { get; set; } = [];

        /// <summary>The deepest nesting inside.</summary>
        public int Depth { get; set; }

        /// <summary>Calls and brackets the text leaves open, from the outside in.</summary>
        public List<(Macro? Macro, int Argument)> LeftOpen { get; set; } = [];

        /// <summary>Brackets it closes that were open before.</summary>
        public int Closes { get; set; }

        /// <summary>Whether a macro given to it is called in it, or in one it passes that on to.</summary>
        public bool CallsParameter { get; set; }

        /// <summary>When the text ends with the name of a macro with parameters: a bracket may follow outside.</summary>
        public Macro? Last { get; set; }
    }

    private sealed class Text(string path, List<Piece> pieces)
    {
        public string Path { get; } = path;

        public List<Piece> Pieces { get; } = pieces;

        public double? Size { get; set; }
    }

    /// <summary>A macro given from outside.</summary>
    public void Define(string name, string value) => Add(name, new Definition(null, [.. Scan("", value, null).Where(piece => piece.Kind != Kind.LineEnd)]));

    /// <summary>Takes the definitions of a file. Files are numbered in this order.</summary>
    /// <exception cref="FxException">The file itself is too much.</exception>
    public void Read(string path, string text)
    {
        var defined = false;
        var pieces = Scan(path, text, (name, definition) =>
        {
            Add(name, definition);
            defined = true;
        });
        _texts.Add(new Text(path, pieces));
        var count = _given.Count;
        CollectGiven(pieces);
        if (defined || _given.Count > count)
        {
            // The rest of an open file, and later uses of any other, see the new macros.
            _largestGiven = null;
            foreach (var macro in _macros.Values)
            {
                macro.Measure = null;
            }

            foreach (var other in _texts)
            {
                other.Size = null;
            }
        }
    }

    /// <summary>To be called each time the compiler is about to get the file, and <see cref="Close"/> when it is through.</summary>
    /// <exception cref="FxException">Everything together would become too much.</exception>
    public void Open(int index)
    {
        _open.Push(_texts[index]);
        var total = _closed;
        foreach (var text in _open)
        {
            total += text.Size ??= Walk(text.Path, text.Pieces);
            if (total > MaxSize)
            {
                throw new FxException(text.Path, 0, "マクロを展開した結果が大きくなりすぎます。");
            }
        }
    }

    /// <summary>The compiler leaves the file opened last. No macro is new since then, so its size is the right one.</summary>
    public void Close() => _closed += _open.Pop().Size ?? 0;

    private void Add(string name, Definition definition)
    {
        if (!_macros.TryGetValue(name, out var macro))
        {
            _macros.Add(name, macro = new Macro());
        }

        macro.Definitions.Add(definition);
        CollectGiven(definition.Body);
    }

    private void CollectGiven(IReadOnlyList<Piece> pieces)
    {
        for (var i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Kind == Kind.Word && !(i + 1 < pieces.Count && pieces[i + 1].Kind == Kind.Open))
            {
                _given.Add(pieces[i].Word);
            }
        }
    }

    /// <summary>What a call of a macro that is only known as a parameter comes to at most.</summary>
    private Measure LargestGiven(string path, int line, int chain)
    {
        if (_largestGiven is { } known)
        {
            return known;
        }

        var (size, uses, depth) = (1.0, 1.0, 0);
        foreach (var word in _given)
        {
            if (_macros.TryGetValue(word, out var macro) && !macro.Busy)
            {
                var measure = Resolve(macro, path, line, chain + 1);
                measure = measure.TakesArguments || measure.Last is not { Busy: false } last ? measure : Resolve(last, path, line, chain + 1);
                if (measure.TakesArguments)
                {
                    (size, uses, depth) = (Math.Max(size, measure.Size), Math.Max(uses, measure.Uses.DefaultIfEmpty().Max()), Math.Max(depth, measure.Depth));
                }
            }
        }

        var largest = new Measure { TakesArguments = true, Size = size, Uses = [uses], Depth = depth };
        _largestGiven = _busy == 0 ? largest : null;
        return largest;
    }

    private Measure Resolve(Macro macro, string path, int line, int chain)
    {
        if (macro.Measure is { } known)
        {
            return known;
        }

        if (chain > MaxChain)
        {
            throw new FxException(path, line, "マクロの入れ子が深すぎます。");
        }

        _circles = _busy == 0 ? 0 : _circles;
        var circles = _circles;
        macro.Busy = true;
        _busy++;
        var all = new Measure();
        foreach (var definition in macro.Definitions)
        {
            var one = new Measure
            {
                TakesArguments = definition.Parameters is not null,
                Uses = new double[definition.Parameters?.Length ?? 0],
                Depths = new int[definition.Parameters?.Length ?? 0],
            };
            one.Size = 1 + Walk(path, definition.Body, definition.Parameters, one, macro, line, chain);
            all.TakesArguments |= one.TakesArguments;
            all.Size = Math.Max(all.Size, one.Size);
            all.Depth = Math.Max(all.Depth, one.Depth);
            all.Closes = Math.Max(all.Closes, one.Closes);
            all.LeftOpen = one.LeftOpen.Count > all.LeftOpen.Count ? one.LeftOpen : all.LeftOpen;
            all.Last ??= one.Last;
            all.CallsParameter |= one.CallsParameter;
            all.Uses = [.. Longest(all.Uses, one.Uses).Select((_, i) => Math.Max(all.Uses.ElementAtOrDefault(i), one.Uses.ElementAtOrDefault(i)))];
            all.Depths = [.. Longest(all.Depths, one.Depths).Select((_, i) => Math.Max(all.Depths.ElementAtOrDefault(i), one.Depths.ElementAtOrDefault(i)))];
        }

        macro.Busy = false;
        _busy--;

        // As in C, a macro is not expanded again inside itself. A measure taken inside a circle is therefore only
        // right at this place, and is not kept.
        macro.Measure = _busy == 0 || circles == _circles ? all : null;
        return all;

        static T[] Longest<T>(T[] a, T[] b) => a.Length > b.Length ? a : b;
    }

    /// <summary>
    /// Goes through a file or the body of a macro and returns the size of the result. For a body,
    /// <paramref name="measure"/> gets the rest.
    /// </summary>
    private double Walk(string path, IReadOnlyList<Piece> pieces, string[]? parameters = null, Measure? measure = null, Macro? self = null, int line = 0, int chain = 0)
    {
        Steps += pieces.Count;
        var size = 0.0;
        Level? level = null;
        var other = 0;
        var branches = new Stack<(Level? Level, int Other)>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            line = measure is null ? piece.Line : line;
            var factor = level?.Factor ?? 1;
            var macro = piece.Kind == Kind.Word ? _macros.GetValueOrDefault(piece.Word) : null;
            switch (piece.Kind)
            {
                case Kind.Word when parameters is not null && Array.IndexOf(parameters, piece.Word) is >= 0 and var parameter:
                    measure!.Uses[parameter] += factor;
                    measure.Depths[parameter] = Math.Max(measure.Depths[parameter], level?.Depth ?? 0);
                    measure.CallsParameter |= level is { InCaller: true };
                    if (Next(ref i))
                    {
                        measure.CallsParameter = true;
                        OpenGiven();
                    }

                    break;
                case Kind.Word when macro is { Busy: false }:
                    var use = Resolve(macro, path, line, chain + 1);
                    size += factor * (use.Size + piece.Length);
                    Check((level?.Depth ?? 0) + other + use.Depth);
                    for (var closes = Math.Min(use.Closes, MaxNesting); closes > 0; closes--)
                    {
                        Close();
                    }

                    foreach (var (called, argument) in use.LeftOpen)
                    {
                        Open(called, argument);
                    }

                    // The bracket that follows belongs to this macro, or to the one its text ends with.
                    var target = use.TakesArguments ? macro : use.Last;
                    if (target is not null && Next(ref i))
                    {
                        Open(target, 0);
                    }
                    else if (target is not null)
                    {
                        if (level is { InCall: true } && (use.CallsParameter || target.Measure is { CallsParameter: true }))
                        {
                            throw new FxException(path, line, $"マクロ「{piece.Word}」は、受け取ったマクロを呼び出すため、別のマクロの引数には使えません。");
                        }

                        if (measure is not null && i == pieces.Count - 1)
                        {
                            measure.Last = target;
                        }
                    }

                    break;
                case Kind.Word when macro is { Busy: true } && macro != self:
                    size += factor * piece.Length;
                    if (++_circles > MaxCircles)
                    {
                        throw new FxException(path, line, "マクロが互いを使い合っていて、大きくなりすぎます。");
                    }

                    break;
                case Kind.Open:
                    size += factor * piece.Length;
                    Open(null, 0);
                    break;
                case Kind.Close:
                    size += factor * piece.Length;
                    var call = level is { Macro: not null };
                    Close();

                    // The result of a macro can be the name of another.
                    if (call && Next(ref i))
                    {
                        OpenGiven();
                    }

                    break;
                case Kind.Comma:
                    size += factor * piece.Length;
                    if (level is { Macro: { } inner })
                    {
                        // Another argument of the same call.
                        level = At(level.Outer, inner, level.Argument + 1);
                    }

                    break;
                case Kind.OpenOther:
                    size += factor * piece.Length;
                    other++;
                    Check((level?.Depth ?? 0) + other);
                    break;
                case Kind.CloseOther:
                    size += factor * piece.Length;
                    other = Math.Max(0, other - 1);
                    break;
                case Kind.If:
                    branches.Push((level, other));
                    break;
                case Kind.Else when branches.TryPeek(out var start):
                    (level, other) = start;
                    break;
                case Kind.EndIf:
                    branches.TryPop(out _);
                    break;
                case Kind.LineEnd or Kind.Else:
                    break;
                default:
                    size += factor * piece.Length;
                    break;
            }
        }

        if (measure is not null)
        {
            for (; level is not null; level = level.Outer)
            {
                measure.LeftOpen.Add((level.Macro, level.Argument));
            }

            measure.LeftOpen.Reverse();
        }

        return size;

        bool Next(ref int i)
        {
            var next = i + 1;
            while (next < pieces.Count && pieces[next].Kind == Kind.LineEnd)
            {
                next++;
            }

            if (next >= pieces.Count || pieces[next].Kind != Kind.Open)
            {
                return false;
            }

            i = next;
            return true;
        }

        void Open(Macro? called, int argument)
        {
            level = At(level, called, argument);
            Check(level.Depth + other);
        }

        void OpenGiven()
        {
            var largest = LargestGiven(path, line, chain);
            size += (level?.Factor ?? 1) * largest.Size;
            level = new Level(level, null, 0, (level?.Factor ?? 1) * largest.Uses[0], (level?.Depth ?? 0) + 1) { InCall = true };
            Check(level.Depth + other + largest.Depth);
        }

        Level At(Level? outer, Macro? called, int argument)
        {
            var (factor, depth) = (outer?.Factor ?? 1, (outer?.Depth ?? 0) + 1);
            if (called is { Busy: false })
            {
                // An argument that does not appear is still expanded once.
                var use = Resolve(called, path, line, chain + 1);
                factor *= Math.Max(1, use.Uses.ElementAtOrDefault(argument));
                depth += use.Depths.ElementAtOrDefault(argument);
            }

            return new Level(outer, called, argument, factor, depth);
        }

        void Close()
        {
            if (level is not null)
            {
                level = level.Outer;
            }
            else if (measure is not null)
            {
                measure.Closes = Math.Min(measure.Closes + 1, MaxNesting);
            }
        }

        void Check(int depth)
        {
            if (depth > MaxNesting)
            {
                throw new FxException(path, line, "かっこの入れ子が深すぎます。");
            }

            if (measure is not null)
            {
                measure.Depth = Math.Max(measure.Depth, depth);
            }
        }
    }

    /// <summary>Splits text into pieces, without comments. Definitions go to <paramref name="define"/> if there is one.</summary>
    private static List<Piece> Scan(string path, string text, Action<string, Definition>? define)
    {
        var pieces = new List<Piece>();
        var (line, lineStart, first) = (1, true, 0);
        long size = 0;

        // Within a directive a line break ends it; "directive" is its name then.
        string? directive = null;
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c == '\n')
            {
                EndLine();
                (lineStart, i) = (true, i + 1);
                line++;
            }
            else if (c == '\\' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                line++;
                i += 2;
            }
            else if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                i = End(text.IndexOf('\n', i));
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = End(text.IndexOf("*/", i + 2, StringComparison.Ordinal));
                line += text.AsSpan(i, end - i).Count('\n');
                i = Math.Min(end + 2, text.Length);
            }
            else if (c == '#' && lineStart && define is not null)
            {
                for (i++; i < text.Length && text[i] is ' ' or '\t'; i++)
                {
                }

                var start = i;
                i = EndOfWord(i);
                (directive, first, lineStart) = (text[start..i], pieces.Count, false);
                if (directive is "if" or "ifdef" or "ifndef" or "else" or "elif" or "endif")
                {
                    pieces.Add(new Piece(directive[0] == 'i' ? Kind.If : directive == "endif" ? Kind.EndIf : Kind.Else, "", 0, line));
                    first++;
                }
            }
            else
            {
                lineStart = false;
                var start = i;
                if (char.IsAsciiLetterOrDigit(c) || c == '_')
                {
                    i = EndOfWord(i);
                    pieces.Add(new Piece(char.IsAsciiDigit(c) ? Kind.Other : Kind.Word, char.IsAsciiDigit(c) ? "" : text[start..i], i - start + 1, line));
                }
                else if (c == '"')
                {
                    for (i++; i < text.Length && text[i] is not ('"' or '\n'); i++)
                    {
                        i += text[i] == '\\' && i + 1 < text.Length && text[i + 1] != '\n' ? 1 : 0;
                    }

                    i += i < text.Length && text[i] == '"' ? 1 : 0;
                    pieces.Add(new Piece(Kind.Other, "", i - start + 1, line));
                }
                else
                {
                    i++;

                    // "F(" with a parameter list only without a space between.
                    var glued = start > 0 && (char.IsAsciiLetterOrDigit(text[start - 1]) || text[start - 1] == '_');
                    var kind = c switch
                    {
                        '(' => Kind.Open, ')' => Kind.Close, ',' => Kind.Comma, '[' or '{' => Kind.OpenOther, ']' or '}' => Kind.CloseOther, _ => Kind.Other,
                    };
                    pieces.Add(new Piece(kind, kind == Kind.Open && glued ? "(" : "", 2, line));
                }

                size += i - start;
                if (size > MaxSize)
                {
                    throw new FxException(path, line, "ファイルが大きすぎます。");
                }
            }
        }

        EndLine();
        return pieces;

        void EndLine()
        {
            switch (directive)
            {
                case null:
                    if (pieces.Count > 0 && pieces[^1].Kind != Kind.LineEnd)
                    {
                        pieces.Add(new Piece(Kind.LineEnd, "", 0, line));
                    }

                    return;
                case "if" or "elif":
                    // A bracket on the next line does not belong to it.
                    pieces.Add(new Piece(Kind.Other, "", 1, line));
                    break;
                case "define" when first < pieces.Count && pieces[first].Kind == Kind.Word:
                    define!(pieces[first].Word, ToDefinition(pieces[(first + 1)..]));
                    pieces.RemoveRange(first, pieces.Count - first);
                    break;
                default:
                    pieces.RemoveRange(first, pieces.Count - first);
                    break;
            }

            directive = null;
        }

        int EndOfWord(int i)
        {
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_'))
            {
                i++;
            }

            return i;
        }

        int End(int found) => found < 0 ? text.Length : found;
    }

    /// <param name="pieces">What follows the name.</param>
    private static Definition ToDefinition(List<Piece> pieces)
    {
        if (pieces is not [{ Kind: Kind.Open, Word: "(" }, ..])
        {
            return new Definition(null, [.. pieces]);
        }

        var end = pieces.FindIndex(piece => piece.Kind == Kind.Close);
        return end < 0
            ? new Definition(null, [.. pieces])
            : new Definition([.. pieces[..end].Where(piece => piece.Kind == Kind.Word).Select(piece => piece.Word)], [.. pieces[(end + 1)..]]);
    }
}
