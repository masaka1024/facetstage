namespace FacetStage.Fx;

internal enum ScalarKind { Float, Int, UInt, Bool }

/// <summary>float, int3, float4x4 and so on. A vector has one row.</summary>
internal sealed record NumericType(ScalarKind Kind, int Rows, int Columns)
{
    public int Components => Rows * Columns;

    /// <summary>Null when the word is not a numeric type.</summary>
    public static NumericType? Find(string word)
    {
        foreach (var (name, kind) in Scalars)
        {
            if (word.StartsWith(name, StringComparison.Ordinal))
            {
                switch (word.AsSpan(name.Length))
                {
                    case []:
                        return new NumericType(kind, 1, 1);
                    case [>= '1' and <= '4' and var columns]:
                        return new NumericType(kind, 1, columns - '0');
                    case [>= '1' and <= '4' and var rows, 'x', >= '1' and <= '4' and var columns]:
                        return new NumericType(kind, rows - '0', columns - '0');
                }
            }
        }

        return null;
    }

    private static readonly (string Name, ScalarKind Kind)[] Scalars =
    [
        ("float", ScalarKind.Float), ("half", ScalarKind.Float), ("double", ScalarKind.Float), ("int", ScalarKind.Int),
        ("uint", ScalarKind.UInt), ("dword", ScalarKind.UInt), ("bool", ScalarKind.Bool),
    ];
}

/// <summary>A type as written. Neither numeric nor a struct means texture, sampler, string and the like.</summary>
/// <param name="Dimensions">Array sizes that belong to a typedef.</param>
internal sealed record TypeRef(string Name, NumericType? Numeric, FxStruct? Struct, int[] Dimensions)
{
    public bool IsSampler => Name.StartsWith("sampler", StringComparison.OrdinalIgnoreCase);
}

/// <param name="Depth">1, or one more than the deepest struct in it.</param>
/// <param name="Members">All that are in it, also those of the structs in it.</param>
/// <param name="Numbers">How many numbers it holds, at most <see cref="MaxNumbers"/> + 1; null when an array size in it cannot be computed here.</param>
internal sealed record FxStruct(string Name, int Depth, long Members, long? Numbers)
{
    /// <summary>
    /// For all global variables of an effect together. The compiler itself refuses arrays of more than 65536 vectors, but not when structs are in
    /// between, and then takes gigabytes.
    /// </summary>
    public const int MaxNumbers = 4 << 16;

    /// <summary>Structs that hold each other twice double with every step, and the compiler goes through all of it.</summary>
    public const int MaxMembers = 1 << 16;

    /// <summary>For everything that goes through structs by calling itself.</summary>
    public const int MaxDepth = 64;
}

/// <summary>"compile vs_3_0 Name(arguments)" with its place. A call that cannot be used has a problem instead.</summary>
internal sealed record ShaderCall(string Profile, string Entry, string[] Arguments, int File, int Line, string? Problem = null);

/// <summary>What stands between the braces of a pass or of a stateblock_state.</summary>
internal sealed class PassStates
{
    /// <summary>Null when it is not mentioned; with a call of null for NULL.</summary>
    public ShaderSetting? Vertex { get; set; }

    /// <inheritdoc cref="Vertex"/>
    public ShaderSetting? Pixel { get; set; }

    /// <summary>Each state once.</summary>
    public List<RenderStateSetting> Settings { get; } = [];

    public void Set(RenderStateSetting setting)
    {
        Settings.RemoveAll(other => other.Name == setting.Name);
        Settings.Add(setting);
    }

    /// <summary>As if all that is in the other one were written here.</summary>
    public void Set(PassStates block)
    {
        Vertex = block.Vertex ?? Vertex;
        Pixel = block.Pixel ?? Pixel;
        block.Settings.ForEach(Set);
    }
}

internal sealed record ShaderSetting(ShaderCall? Call);

/// <summary>What the parser knows beyond the public model.</summary>
internal sealed class FxSymbols
{
    public Dictionary<string, FxStruct> Structs { get; } = [];
    public Dictionary<string, TypeRef> Typedefs { get; } = [];

    /// <summary>Values of global constants, for sizes, states and defaults written with them.</summary>
    public Dictionary<string, FxValue> Constants { get; } = [];

    public Dictionary<string, FxParam> Params { get; } = [];

    /// <summary>Effects are written for D3DX, which wants the exact name, and are often used where case is ignored.</summary>
    /// <param name="warn">Hears when the name is only right without its case, or fits several parameters then.</param>
    public FxParam? FindParam(string name, Action<string>? warn)
    {
        if (Params.TryGetValue(name, out var exact))
        {
            return exact;
        }

        return FindOtherCase(name, warn);
    }

    /// <summary>Apart from <see cref="FindParam"/>, which then needs no new memory for a name that is right.</summary>
    private FxParam? FindOtherCase(string name, Action<string>? warn)
    {
        var others = Params.Values.Where(parameter => parameter.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        switch (others)
        {
            case [var one]:
                warn?.Invoke($"「{name}」はありません。大文字と小文字だけが違う「{one.Name}」を使います。");
                return one;
            case [_, _]:
                warn?.Invoke($"「{name}」はありません。大文字と小文字だけが違う名前がいくつもあり、どれか決められません。");
                return null;
            default:
                return null;
        }
    }

    public Dictionary<string, ShaderCall?> ShaderVariables { get; } = [];

    /// <summary>The variables of the type stateblock.</summary>
    public Dictionary<string, PassStates> StateBlocks { get; } = [];

    /// <summary>Parts of the source that only mean something to the effect framework.</summary>
    public List<(int Start, int End)> EffectOnly { get; } = [];
}
