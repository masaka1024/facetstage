using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FacetStage.Formats;
using FacetStage.FxHost;

namespace FacetStage.Fx;

/// <summary>An effect after its includes and macros were expanded.</summary>
/// <param name="Text">Its #line directives name files as <see cref="FxPreprocessor.FilePrefix"/> and an index into Files.</param>
/// <param name="Files">Full paths; the effect itself is the first.</param>
internal sealed record ExpandedSource(string Text, string[] Files);

/// <summary>
/// Reads an effect with everything it includes and lets d3dcompiler expand it. The compiler gets UTF-8 text and
/// plain names instead of paths, so neither the encoding of a file nor that of its folder can get in the way.
/// </summary>
internal sealed partial class FxPreprocessor
{
    /// <summary>Stands for a file in #line directives and compiler messages, followed by the index of the file.</summary>
    public const string FilePrefix = "facetstage_f";

    private const string IncludePrefix = "facetstage_i";

    /// <summary>The compiler has a limit of its own a little above this, with a less helpful message.</summary>
    private const int MaxDepth = 30;
    private const int MaxIncludes = 10_000;
    private const long MaxBytes = 64 << 20;

    /// <summary>Of the entries in the cache. Raise it whenever they or the text given to the compiler change.</summary>
    private const int Version = 1;

    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    private readonly List<string> _files = [];

    /// <summary>Where an include was looked for and not found.</summary>
    private readonly List<string> _missing = [];
    private readonly Dictionary<string, (int Index, byte[] Text)> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Name, int Owner)> _includes = [];
    private readonly Stack<int> _open = new();
    private readonly MacroEstimate _estimate = new();

    /// <summary>The includes in the order the compiler asked for them; no name where it was done with the last one.</summary>
    private readonly List<(string? Name, byte[]? Text)> _steps = [];

    private FxException? _error;
    private long _bytes;
    private int _count;

    private FxPreprocessor()
    {
    }

    [GeneratedRegex("""^([ \t]*#[ \t]*include[ \t]*)(?:"([^"\n]*)"|<([^>\n]*)>)""", RegexOptions.Multiline)]
    private static partial Regex IncludeLine { get; }

    /// <summary>One line of compiler output: file index, line, and the rest.</summary>
    [GeneratedRegex(FilePrefix + @"(\d+)\((\d+)[^)]*\): (?:error|internal error)\s*(.*)$", RegexOptions.Multiline)]
    private static partial Regex ErrorLine { get; }

    /// <param name="cache">Keeps the result, so that the compiler is needed only after a change; null for none.</param>
    /// <param name="hosts">Where the compiler runs.</param>
    /// <exception cref="OperationCanceledException"/>
    public static ExpandedSource Expand(string path, KeyValuePair<string, string>[] macros, ShaderCache? cache, ShaderHostClient hosts, CancellationToken cancel = default)
    {
        path = Path.GetFullPath(path);
        var (preprocessor, source) = Start(path, macros);
        try
        {
            return Expand(ref preprocessor, source, path, macros, cache, hosts, cancel);
        }
        catch (FxException error)
        {
            throw error.With([.. preprocessor._files, .. preprocessor._missing]);
        }
    }

    private static ExpandedSource Expand(
        ref FxPreprocessor preprocessor, byte[] source, string path, KeyValuePair<string, string>[] macros, ShaderCache? cache, ShaderHostClient hosts, CancellationToken cancel)
    {
        var key = ShaderCache.Key([$"expanded {Version}", ShaderCompiler.Version, path, Encoding.UTF8.GetString(source), .. macros.SelectMany(macro => new[] { macro.Key, macro.Value })]);
        if (cache?.Read(key) is { } stored)
        {
            if (preprocessor.Repeat(stored) is { } known)
            {
                return known;
            }

            // An include is another one now.
            (preprocessor, source) = Start(path, macros);
        }

        if (cache?.FailureOf(key) is { } failed)
        {
            if (preprocessor.Repeat(failed.Record) is not null)
            {
                throw Failure(failed.Error);
            }

            (preprocessor, source) = Start(path, macros);
        }

        CompilerOutput output;
        try
        {
            output = hosts.Preprocess(new PreprocessRequest(source, FilePrefix + "0", macros), preprocessor.Open, preprocessor.Close, cancel);
        }
        catch (ShaderHostException error)
        {
            if (error.IsLasting)
            {
                cache?.RememberFailure(key, preprocessor.Record([]), error);
            }

            throw Failure(error);
        }

        if (preprocessor._error is { } problem)
        {
            throw problem;
        }

        if (output.Code is null || ErrorLine.IsMatch(output.Messages))
        {
            throw Error([.. preprocessor._files], output.Messages, path, 0, "展開できません");
        }

        cache?.Write(key, preprocessor.Record(output.Code));
        return preprocessor.Result(output.Code);

        FxException Failure(ShaderHostException error) => new(path, 0, $"展開できません（{error.Message}）。", error);
    }

    /// <summary>Reads the effect itself and returns its text for the compiler.</summary>
    private static (FxPreprocessor Preprocessor, byte[] Source) Start(string path, KeyValuePair<string, string>[] macros)
    {
        var preprocessor = new FxPreprocessor();
        foreach (var (name, value) in macros)
        {
            preprocessor._estimate.Define(name, value);
        }

        var source = preprocessor.Load(path, path);
        preprocessor._open.Push(0);
        preprocessor._estimate.Open(0);
        return (preprocessor, source);
    }

    // Outside strings the compiler takes text that is not ASCII apart; the parser then complains about it.
    private ExpandedSource Result(byte[] code) => new(Encoding.UTF8.GetString(code).TrimEnd('\0'), [.. _files]);

    /// <summary>The result with what the compiler asked for and got: with the same answers it would do the same again.</summary>
    private byte[] Record(byte[] code)
    {
        using var record = new MemoryStream();
        using var writer = new BinaryWriter(record);
        writer.Write(_steps.Count);
        foreach (var (name, text) in _steps)
        {
            writer.Write(name is not null);
            if (name is not null)
            {
                writer.Write(name);
                writer.Write(SHA256.HashData(text!));
            }
        }

        writer.Write(code);
        return record.ToArray();
    }

    /// <summary>Goes through the includes as the compiler did then. Null when one of them is no longer the same.</summary>
    private ExpandedSource? Repeat(byte[] record)
    {
        using var reader = new BinaryReader(new MemoryStream(record));
        for (var steps = reader.ReadInt32(); steps > 0; steps--)
        {
            if (!reader.ReadBoolean())
            {
                Close();
            }
            else if (Open(reader.ReadString()) is not { } text || !SHA256.HashData(text).AsSpan().SequenceEqual(reader.ReadBytes(SHA256.HashSizeInBytes)))
            {
                return null;
            }
        }

        return Result(reader.ReadBytes(record.Length));
    }

    /// <summary>Finds the first error in compiler output and the original line it is about.</summary>
    public static FxException Error(string[] files, string messages, string fallbackFile, int fallbackLine, string what)
    {
        foreach (Match match in ErrorLine.Matches(messages))
        {
            if (int.TryParse(match.Groups[1].Value, out var index) && index < files.Length && int.TryParse(match.Groups[2].Value, out var line))
            {
                return new FxException(files[index], line, $"{what}（{match.Groups[3].Value.Trim()}）。");
            }
        }

        // Messages about generated code, or about nothing in particular.
        var text = messages.Split('\n').FirstOrDefault(line => line.Contains("error", StringComparison.Ordinal)) ?? messages;
        text = text[Math.Max(0, text.IndexOf("error", StringComparison.Ordinal))..];
        return new FxException(fallbackFile, fallbackLine, $"{what}（{text.Trim()}）。");
    }

    /// <summary>The text of an include, or null when it cannot be used; then the error waits here until the compiler has returned.</summary>
    private byte[]? Open(string name)
    {
        var asked = name;
        try
        {
            var owner = _open.Peek();
            if (name.StartsWith(IncludePrefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(IncludePrefix.Length), out var number) && number < _includes.Count)
            {
                (name, owner) = _includes[number];
            }

            if (_open.Count >= MaxDepth || ++_count > MaxIncludes)
            {
                throw new FxException(_files[owner], 0, $"「{name}」の読み込みが深すぎるか多すぎます。自分自身を読み込んでいないか確認してください。");
            }

            if (ForeignPath.Is(name))
            {
                throw new FxException(_files[owner], LineOfInclude(name, owner), $"読み込むファイル「{name}」は、ほかのPCや機器を指しているので読みません。");
            }

            var path = Find(name, owner) ?? throw new FxException(_files[owner], LineOfInclude(name, owner), $"読み込むファイル「{name}」がありません。");
            var text = Load(path, _files[owner]);
            _bytes += text.Length;
            if (_bytes > MaxBytes)
            {
                throw new FxException(_files[0], 0, "読み込むファイルの合計が大きすぎます。");
            }

            _estimate.Open(_loaded[path].Index);
            _open.Push(_loaded[path].Index);
            _steps.Add((asked, text));
            return text;
        }
        catch (FxException error)
        {
            _error ??= error;
            return null;
        }
    }

    private void Close()
    {
        _open.Pop();
        _estimate.Close();
        _steps.Add(default);
    }

    /// <summary>Looks beside the including file first, then beside the files that led to it.</summary>
    private string? Find(string name, int owner)
    {
        name = name.Replace('\\', '/');
        foreach (var folder in _open.Prepend(owner).Select(index => Path.GetDirectoryName(_files[index])!).Distinct())
        {
            if (ForeignPath.Full(name, folder) is not { } path)
            {
                continue;
            }

            if (File.Exists(path))
            {
                return path;
            }

            _missing.Add(path);
        }

        return null;
    }

    private int LineOfInclude(string name, int owner)
    {
        var number = _includes.IndexOf((name, owner));
        var text = Encoding.UTF8.GetString(_loaded[_files[owner]].Text);
        var position = number < 0 ? -1 : text.IndexOf($"\"{IncludePrefix}{number}\"", StringComparison.Ordinal);

        // The text starts with a #line directive that is not in the file.
        return position < 0 ? 0 : text.AsSpan(0, position).Count('\n');
    }

    private byte[] Load(string path, string requestedBy)
    {
        if (_loaded.TryGetValue(path, out var known))
        {
            return known.Text;
        }

        string text;
        try
        {
            if (new FileInfo(path).Length > MaxBytes)
            {
                throw new FxException(path, 0, "ファイルが大きすぎます。");
            }

            text = Decode(File.ReadAllBytes(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new FxException(requestedBy, 0, $"「{path}」を読めません。{FileProblem.Reason(error)}", error);
        }

        if (text.Contains('\0'))
        {
            throw new FxException(path, 0, "文字のファイルではありません。変換済みのエフェクト（.fxo）には対応していません。");
        }

        _estimate.Read(path, text);
        var index = _files.Count;
        _files.Add(path);
        text = IncludeLine.Replace(text, match =>
        {
            _includes.Add((match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value, index));
            return $"{match.Groups[1].Value}\"{IncludePrefix}{_includes.Count - 1}\"";
        });
        var bytes = Encoding.UTF8.GetBytes($"#line 1 \"{FilePrefix}{index}\"\n{text}\n");
        _loaded.Add(path, (index, bytes));
        return bytes;
    }

    /// <summary>Effect files for MMD are Shift_JIS or UTF-8, mostly without a mark saying which.</summary>
    private static string Decode(byte[] bytes)
    {
        string text;
        if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
        {
            text = (bytes[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(bytes, 2, bytes.Length - 2);
        }
        else
        {
            var start = bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
            try
            {
                text = Utf8.GetString(bytes, start, bytes.Length - start);
            }
            catch (DecoderFallbackException)
            {
                text = ShiftJis.GetString(bytes, start, bytes.Length - start);
            }
        }

        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }
}
