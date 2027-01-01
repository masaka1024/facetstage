using System.Security.Cryptography;
using System.Text;

namespace FacetStage.Fx;

/// <summary>Something in an effect that was left out.</summary>
/// <param name="File">Full path of the file it stands in.</param>
/// <param name="Line">Counted from 1.</param>
internal readonly record struct FxWarning(string File, int Line, string Reason)
{
    public override string ToString() => $"「{File}」の{Line}行目: {Reason}";
}

/// <summary>An effect file (.fx, .fxsub) read into its parameters, samplers and techniques. Does not change; safe for several threads.</summary>
public sealed class FxEffect
{
    private readonly Lazy<string> _identity;
    private readonly Lazy<string> _shaderText;

    private FxEffect(ExpandedSource source, FxParser parser)
    {
        Source = source.Text;
        Dependencies = source.Files;
        Params = [.. parser.Params];
        Samplers = [.. parser.Samplers];
        Techniques = [.. parser.Techniques.Select(StandardVertex.Complete)];
        Places = [.. parser.Warnings];
        Warnings = [.. Places.Select(warning => warning.ToString())];
        Symbols = parser.Symbols;
        ShaderSource = FxShaderSource.Create(source.Text, parser.Symbols);
        _shaderText = new Lazy<string>(() => FxShaderSource.WithoutPlaces(ShaderSource));
        _identity = new Lazy<string>(() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FxShaderSource.WithoutPlaces(Source)))));
    }

    /// <summary>Global variables except static ones and samplers, in the order of the file.</summary>
    public FxParam[] Params { get; }

    public FxSampler[] Samplers { get; }

    public FxTechnique[] Techniques { get; }

    /// <summary>The text with includes and macros expanded. File names in it are replaced by numbers.</summary>
    public string Source { get; }

    /// <summary>Full paths of all files that were read: the effect itself first, then what it includes.</summary>
    public string[] Dependencies { get; }

    /// <summary>Things that were left out, for the user, each with its place.</summary>
    public string[] Warnings { get; }

    /// <summary>The same in parts.</summary>
    internal FxWarning[] Places { get; }

    /// <summary>
    /// Hash of the expanded text without the places it comes from. Equal ones have the same shaders, states and
    /// scripts. They can still look different: relative paths in the effect, such as those of ResourceName, start
    /// from its own folder. Whoever shares textures has to look at the folder as well.
    /// </summary>
    public string Identity => _identity.Value;

    internal FxSymbols Symbols { get; }

    /// <summary>What the shader compiler gets to see: the source without techniques.</summary>
    internal string ShaderSource { get; }

    /// <summary><see cref="ShaderSource"/> without places, for the cache key.</summary>
    internal string ShaderText => _shaderText.Value;

    /// <summary>MME_MIPMAP is 1 unless <paramref name="macros"/> says otherwise. Failures are <see cref="FxException"/>.</summary>
    /// <param name="cache">Keeps the expanded text; null for none.</param>
    public static FxEffect Load(string path, IReadOnlyDictionary<string, string>? macros = null, ShaderCache? cache = null) =>
        Load(path, macros, cache, ShaderHostClient.Default);

    /// <param name="hosts">Where the compiler runs.</param>
    /// <param name="hasMipmaps">Without them MME does not define MME_MIPMAP at all.</param>
    /// <exception cref="OperationCanceledException"/>
    internal static FxEffect Load(string path, IReadOnlyDictionary<string, string>? macros, ShaderCache? cache, ShaderHostClient hosts, CancellationToken cancel = default, bool hasMipmaps = true)
    {
        var all = new Dictionary<string, string>();
        if (hasMipmaps)
        {
            all.Add("MME_MIPMAP", "1");
        }

        foreach (var (name, value) in macros ?? new Dictionary<string, string>())
        {
            all[name] = value;
        }

        var source = FxPreprocessor.Expand(path, [.. all], cache, hosts, cancel);
        try
        {
            var parser = new FxParser(source);
            parser.Parse();
            if (StandardVertex.IsMissingIn([.. parser.Techniques]))
            {
                source = StandardVertex.AddTo(source);
                parser = new FxParser(source);
                parser.Parse();
            }

            return new FxEffect(source, parser);
        }
        catch (FxException error)
        {
            throw error.With(source.Files);
        }
    }

    /// <summary>The parameter with exactly this name, otherwise the only one with this name in another case.</summary>
    /// <param name="warn">Gets a message for the user when the case was wrong, whether or not that was clear.</param>
    public FxParam? FindParam(string name, Action<string>? warn = null) => Symbols.FindParam(name, warn);
}
