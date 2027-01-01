using System.Collections.Concurrent;
using FacetStage.Formats;
using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>When an effect is run (the annotation ScriptOrder of STANDARDSGLOBAL).</summary>
internal enum EffectOrder { Standard, Preprocess, Postprocess }

/// <summary>One effect file, whatever objects use it: the parameters with their sources and the techniques compiled so far.</summary>
internal sealed class EffectProgram : IDisposable
{
    private readonly ShaderCache _cache;
    private readonly EffectCompiler _compiler;
    private readonly Action<string> _warn;
    private readonly Action<EffectNote>? _note;

    /// <summary>What was said of it. Some faults show again with every frame.</summary>
    private readonly HashSet<EffectNote> _noted = [];
    private readonly PipelineCache? _pipelines;
    private readonly CancellationToken _cancel;
    private readonly Dictionary<string, ValueSource> _sources = [];

    /// <summary>By the names that scripts and shaders use, which can be written wrong.</summary>
    private readonly Dictionary<string, FxParam?> _params = [];

    /// <summary>For the parameters without a source: what <see cref="Value"/> gives for them.</summary>
    private readonly Dictionary<string, float[]> _values = [];
    private readonly Dictionary<FxTechnique, PreparedTechnique> _techniques = [];
    private readonly Dictionary<string, Animation?> _animations = [];

    /// <summary>What techniques were asked for so far.</summary>
    private readonly HashSet<(MmdPass Pass, int Material, bool HasTexture, bool HasSphere, bool UsesToon)> _asked = [];

    /// <param name="warn">Gets messages for the user, already with the name of the effect.</param>
    /// <param name="compiler">Null for the usual one.</param>
    /// <param name="pipelines">Is told which shaders are in use; null when nothing is drawn with it.</param>
    /// <param name="cancel">Then this and <see cref="Prepare(FxTechnique)"/> throw an <see cref="OperationCanceledException"/> instead of waiting for the compiler.</param>
    /// <param name="note">Gets the same messages in parts, each one once.</param>
    /// <param name="hasMipmaps">See <see cref="Scene.FrameState.HasMipmaps"/>.</param>
    public EffectProgram(
        string file, ShaderCache cache, Action<string> warn, EffectCompiler? compiler = null, PipelineCache? pipelines = null, CancellationToken cancel = default,
        Action<EffectNote>? note = null, bool hasMipmaps = true)
    {
        (_pipelines, _cancel, _note) = (pipelines, cancel, note);
        File = file;
        Name = Path.GetFileName(file);
        _cache = cache;
        _compiler = compiler ?? EffectCompiler.Default;
        _warn = text =>
        {
            warn($"エフェクト「{Name}」: {text}");
            Note(new EffectNote(File, 0, text));
        };
        Fx = FxEffect.Load(file, null, cache, _compiler.Hosts, cancel, hasMipmaps);
        foreach (var warning in Fx.Places)
        {
            warn($"エフェクト「{Name}」: {warning}");
            Note(new EffectNote(warning.File, warning.Line, warning.Reason));
        }

        foreach (var parameter in Fx.Params)
        {
            if (SemanticBinder.Find(parameter, _warn) is { } source)
            {
                _sources[parameter.Name] = source;
            }

            if (parameter.Annotations.Find("ResourceName") is string picture && ForeignPath.Is(picture))
            {
                _warn($"テクスチャ「{picture}」は、ほかのPCや機器を指しているので読みません。テクスチャなしとして描きます。");
            }
        }

        foreach (var technique in Fx.Techniques)
        {
            foreach (var annotation in technique.Passes.SelectMany(pass => pass.Annotations).Concat(technique.Annotations).Where(annotation => !TechniqueSelector.IsReadable(annotation)))
            {
                _warn($"注釈「{annotation.Name}」の値の種類が正しくありません。書かれていないものとして扱います。");
            }
        }

        var global = Array.Find(Fx.Params, parameter => Is(parameter, "STANDARDSGLOBAL"));
        Order = (global?.Annotations.Find("ScriptOrder") as string)?.ToUpperInvariant() switch
        {
            "POSTPROCESS" => EffectOrder.Postprocess,
            "PREPROCESS" => EffectOrder.Preprocess,
            _ => EffectOrder.Standard,
        };
        IsScene = "scene".Equals(global?.Annotations.Find("ScriptClass") as string, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Full path.</summary>
    public string File { get; }

    /// <summary>File name for messages.</summary>
    public string Name { get; }

    public FxEffect Fx { get; }

    /// <summary>
    /// Why one of the techniques cannot be compiled. From then on the whole effect is out, for every object and with the techniques that were compiled
    /// before: what a frame shows must not depend on which technique, or which object, was asked for first. Null also when only the
    /// program that compiles could not work: then this can be asked again, and <see cref="EffectWorld"/> decides when.
    /// </summary>
    public FxException? Failure { get; private set; }

    public EffectOrder Order { get; }

    /// <summary>It draws the screen and no materials, so it runs once and not for each material.</summary>
    public bool IsScene { get; }

    /// <summary>The names of the textures its scripts draw to.</summary>
    public string[] ScriptedTargets => field ??=
    [
        .. Fx.Techniques.SelectMany(technique => technique.Passes.SelectMany(pass => pass.Annotations).Concat(technique.Annotations))
            .Where(annotation => annotation.Name.Equals("Script", StringComparison.OrdinalIgnoreCase)).Select(annotation => annotation.Value).OfType<string>()
            .SelectMany(ScriptParser.Parse).Where(command => command.Op == ScriptOp.RenderColorTarget && command.Argument.Length > 0)
            .Select(command => Fx.FindParam(command.Argument, _warn)?.Name).OfType<string>().Distinct(),
    ];

    public static bool Is(FxParam parameter, string semantic) => parameter.Semantic.Equals(semantic, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tells the user, with the name of the effect.</summary>
    public Action<string> Warn => _warn;

    private void Note(EffectNote note)
    {
        if (_note is not null && _noted.Add(note))
        {
            _note(note);
        }
    }

    /// <summary>The technique for one thing MMD draws, compiled. Null when the effect has none for it, see <see cref="TechniqueSelector"/>.</summary>
    /// <exception cref="FxException">It cannot be used.</exception>
    public PreparedTechnique? Prepare(MmdPass pass, int material, bool hasTexture, bool hasSphere, bool usesToon)
    {
        _asked.Add((pass, material, hasTexture, hasSphere, usesToon));
        return TechniqueSelector.Select(Fx, pass, material, hasTexture, hasSphere, usesToon) is { } technique ? Prepare(technique) : null;
    }

    /// <summary>
    /// Compiles everything another state of the same file was asked for and checks its render states, to find out whether this one can take its place. What only the
    /// making of a pipeline shows, or a value that a parameter gives to a state, is not found here.
    /// </summary>
    /// <exception cref="FxException">It cannot.</exception>
    /// <exception cref="GpuException">It cannot, because of something that is not supported.</exception>
    public void PrepareLike(EffectProgram other)
    {
        foreach (var (pass, material, hasTexture, hasSphere, usesToon) in other._asked)
        {
            Prepare(pass, material, hasTexture, hasSphere, usesToon);
        }

        foreach (var pass in _techniques.Values.SelectMany(technique => technique.Passes))
        {
            StateMapping.Check(pass.Pass.RenderStates.Apply(RenderStates.Default));
            if (pass.Shaders is not null)
            {
                _pipelines?.Inspect(pass.Shaders);
            }
        }
    }

    /// <summary>To be called when nothing is drawn with it any more. Its shaders are let go.</summary>
    public void Dispose()
    {
        _pipelines?.RemoveUsers(_techniques.Values.SelectMany(technique => technique.Passes).Select(pass => pass.Shaders).OfType<ShaderPair>());
        _techniques.Clear();
    }

    /// <summary>Compiles the passes of a technique that are ever drawn, or finds what was compiled before.</summary>
    /// <exception cref="FxException">One of them cannot be used, or something else of the effect.</exception>
    public PreparedTechnique Prepare(FxTechnique technique)
    {
        // Every object that uses the effect asks, and a shader the compiler does not get done with costs a minute.
        if (Failure is not null)
        {
            throw Failure;
        }

        if (_techniques.TryGetValue(technique, out var prepared))
        {
            return prepared;
        }

        try
        {
            var script = Script(technique.Annotations);
            var passes = Drawn(technique.Passes, script);
            prepared = new PreparedTechnique(technique.Name, script, [.. passes.Zip(CompileAll(passes), Prepare)]);
        }
        catch (FxException error) when (error.HostFailure is null or { IsLasting: true })
        {
            Failure = error;
            throw;
        }

        _techniques.Add(technique, prepared);
        foreach (var shaders in prepared.Passes.Select(pass => pass.Shaders).OfType<ShaderPair>())
        {
            _pipelines?.AddUser(shaders);
        }

        return prepared;
    }

    /// <summary>
    /// The passes the script names, or all without a script. The others may be ones that cannot be compiled: the "Clone" effects keep one whose size is 0
    /// until the user switches it on. D3DX9_43 refuses such a file as a whole (measured); here it can be used on purpose.
    /// </summary>
    private static FxPass[] Drawn(FxPass[] passes, ScriptCommand[]? script)
    {
        if (script is null)
        {
            return passes;
        }

        var named = script.Where(command => command.Op == ScriptOp.Pass).Select(command => PreparedTechnique.Find(passes, pass => pass.Name, command.Argument)).ToHashSet();
        return Array.FindAll(passes, named.Contains);
    }

    /// <summary>
    /// Compiles passes at the same time. An error in the text of one ends those after it, so that always the first error is
    /// reported. When the compiler crashes or reaches a limit, all others end at once: each could take as long again.
    /// </summary>
    /// <returns>Null for a pass that is to be drawn with the shaders of the standard drawing.</returns>
    private ShaderPair?[] CompileAll(FxPass[] passes)
    {
        var pairs = new ShaderPair?[passes.Length];
        var errors = new ConcurrentBag<(int Pass, FxException Error)>();
        CancellationTokenSource[] stops = [.. passes.Select(_ => CancellationTokenSource.CreateLinkedTokenSource(_cancel))];
        Parallel.For(0, passes.Length, i =>
        {
            if (stops[i].IsCancellationRequested || UsesStandard(passes[i]))
            {
                return;
            }

            try
            {
                pairs[i] = PassBridge.Compile(Fx, passes[i], _cache, _compiler, stops[i].Token);
            }
            catch (FxException failure)
            {
                errors.Add((i, failure));
                foreach (var stop in failure.HostFailure is null ? stops.AsSpan(i + 1) : stops)
                {
                    stop.Cancel();
                }
            }
            catch (OperationCanceledException)
            {
                // The error of another pass is there already, or all is given up.
            }
        });
        foreach (var stop in stops)
        {
            stop.Dispose();
        }

        _cancel.ThrowIfCancellationRequested();
        return errors.IsEmpty ? pairs : throw errors.MinBy(item => item.Pass).Error;
    }

    /// <summary>
    /// MME: a pass that sets no shaders is drawn with those of MMD, and with its own render states. One with only a pixel shader has got its vertex shader
    /// already, see <see cref="StandardVertex"/>. UNDECIDED, no recording has it: NULL as a shader, taken as if it were not there, and a pass with only a
    /// vertex shader, which gets both from the standard drawing.
    /// </summary>
    private static bool UsesStandard(FxPass pass) => pass.VertexShader is null || pass.PixelShader is null;

    /// <inheritdoc cref="FxEffect.FindParam"/>
    public FxParam? FindParam(string name)
    {
        if (!_params.TryGetValue(name, out var parameter))
        {
            _params.Add(name, parameter = Fx.FindParam(name, _warn));
        }

        return parameter;
    }

    /// <summary>
    /// The value of a parameter outside of shaders: for scripts and render states. Gives how many of the numbers it has set, 0 when
    /// there is no such parameter. As in D3DX, "name[1]" is an element of an array; what has a semantic has none here.
    /// </summary>
    /// <param name="numbers">Room for <see cref="SemanticBinder.MaxNumbers"/>; a parameter with more of them is cut.</param>
    public int Value(string name, DrawState draw, Span<float> numbers)
    {
        if (name.EndsWith(']'))
        {
            return Element(name, numbers);
        }

        if (FindParam(name) is not { } parameter)
        {
            return 0;
        }

        if (draw.LoopIndexOf(parameter.Name) is { } index)
        {
            numbers[0] = index;
            return 1;
        }

        if (_sources.TryGetValue(parameter.Name, out var source))
        {
            return source(draw, numbers);
        }

        if (!_values.TryGetValue(parameter.Name, out var known))
        {
            known = SemanticBinder.Numbers(parameter.Default, Math.Max(parameter.Rows * parameter.Columns, 1));
            _values.Add(parameter.Name, known = known[..Math.Min(known.Length, SemanticBinder.MaxNumbers)]);
        }

        known.CopyTo(numbers);
        return known.Length;
    }

    private int Element(string name, Span<float> numbers)
    {
        if (!_values.TryGetValue(name, out var known))
        {
            known = [];
            var open = name.IndexOf('[');
            if (open > 0 && int.TryParse(name.AsSpan(open + 1, name.Length - open - 2), out var index)
                && FindParam(name[..open].Trim()) is { } parameter && index >= 0 && index < parameter.Elements && !_sources.ContainsKey(parameter.Name))
            {
                var size = Math.Max(parameter.Rows * parameter.Columns, 1);
                var all = SemanticBinder.Numbers(parameter.Default, size * parameter.Elements);
                known = all[Math.Min(index * size, all.Length)..Math.Min((index + 1) * size, all.Length)];
                known = known[..Math.Min(known.Length, SemanticBinder.MaxNumbers)];
            }

            _values.Add(name, known);
        }

        known.CopyTo(numbers);
        return known.Length;
    }

    /// <summary>How an ANIMATEDTEXTURE moves; null for other textures.</summary>
    public Animation? AnimationOf(FxParam parameter)
    {
        if (!_animations.TryGetValue(parameter.Name, out var animation))
        {
            _animations.Add(parameter.Name, animation = Is(parameter, "ANIMATEDTEXTURE") ? new Animation(this, parameter) : null);
        }

        return animation;
    }

    private PreparedPass Prepare(FxPass pass, ShaderPair? shaders)
    {
        if (shaders is null)
        {
            if ((pass.VsEntry ?? pass.PsEntry) is { } single)
            {
                _warn($"パス「{pass.Name}」のシェーダーは「{single}」だけです。頂点シェーダーとピクセルシェーダーの両方を、標準の描画のものにします。");
            }

            return new PreparedPass(pass, Script(pass.Annotations), null, [], []);
        }

        return new PreparedPass(pass, Script(pass.Annotations), shaders, Sources(shaders.VsConstants), Sources(shaders.PsConstants))
        {
            VsTextureValues = TextureValues(shaders.VsConstants),
            PsTextureValues = TextureValues(shaders.PsConstants),
            HasMaterialTexture = Array.ConvertAll(shaders.Textures, IsOfMaterial),
        };
    }

    private bool IsOfMaterial(TextureSlot slot) =>
        slot.Texture is not null && FindParam(slot.Texture) is { } parameter && (Is(parameter, "MATERIALTEXTURE") || Is(parameter, "MATERIALSPHEREMAP") || Is(parameter, "MATERIALTOONTEXTURE"));

    /// <summary>The parameters with TEXTUREVALUE that the shaders compiled so far read.</summary>
    public IReadOnlyCollection<FxParam> TextureValuesInUse => _textureValues;

    private readonly HashSet<FxParam> _textureValues = [];

    private ConstantEntry[] TextureValues(ConstantLayout layout)
    {
        var found = new List<ConstantEntry>();
        foreach (var entry in layout.Entries)
        {
            if (Array.Find(Fx.Params, parameter => parameter.Name == entry.Name) is { } parameter && Is(parameter, "TEXTUREVALUE"))
            {
                _textureValues.Add(parameter);
                found.Add(entry);
            }
        }

        return [.. found];
    }

    private (ConstantEntry Entry, ValueSource Source)[] Sources(ConstantLayout layout) =>
        [.. layout.Entries.Where(entry => _sources.ContainsKey(entry.Name)).Select(entry => (entry, _sources[entry.Name]))];

    private ScriptCommand[]? Script(Annotation[] annotations)
    {
        if (annotations.Find("Script") is not string text)
        {
            return null;
        }

        var script = ScriptParser.Parse(text);
        foreach (var command in script)
        {
            if (command.Op == ScriptOp.Unknown)
            {
                _warn($"スクリプトの命令「{command.Argument}」が分かりません。無視します。");
            }
        }

        return script;
    }
}

/// <param name="Script">Null when there is none: then all passes run in order.</param>
/// <param name="Passes">Only those that are ever drawn.</param>
internal sealed record PreparedTechnique(string Name, ScriptCommand[]? Script, PreparedPass[] Passes)
{
    /// <summary>Whether one of the passes is drawn with the shaders of the standard drawing.</summary>
    public bool NeedsStandard { get; } = Array.Exists(Passes, pass => pass.Shaders is null);

    /// <summary>The first pass of this name, or the first that differs from it only in letter case.</summary>
    public static T? Find<T>(T[] passes, Func<T, string> nameOf, string name)
        where T : class
    {
        return In(StringComparison.Ordinal) ?? In(StringComparison.OrdinalIgnoreCase);

        // Scripts ask in every frame: nothing may be made for that.
        T? In(StringComparison comparison)
        {
            foreach (var pass in passes)
            {
                if (nameOf(pass).Equals(name, comparison))
                {
                    return pass;
                }
            }

            return null;
        }
    }

    /// <summary>For each LoopByCount of the script where its LoopEnd is; the end of the script if that is missing (chosen).</summary>
    public int[] LoopEnds { get; } = FindLoopEnds(Script ?? []);

    /// <summary>Whether it says itself when everything else is to be drawn.</summary>
    public bool CallsOthers { get; } = Script is not null && Array.Exists(Script, command => command.Op == ScriptOp.ScriptExternal);

    private static int[] FindLoopEnds(ScriptCommand[] script)
    {
        var ends = new int[script.Length];
        Array.Fill(ends, script.Length);
        var open = new Stack<int>();
        for (var i = 0; i < script.Length; i++)
        {
            if (script[i].Op == ScriptOp.LoopByCount)
            {
                open.Push(i);
            }
            else if (script[i].Op == ScriptOp.LoopEnd && open.TryPop(out var start))
            {
                ends[start] = i;
            }
        }

        return ends;
    }
}

/// <param name="Script">Null when there is none: then the geometry is drawn.</param>
/// <param name="Shaders">Null for those of the standard drawing; then what is here for shaders is empty.</param>
/// <param name="VsSources">The parameters the vertex shader needs that do not keep the value of the file.</param>
internal sealed record PreparedPass(
    FxPass Pass, ScriptCommand[]? Script, ShaderPair? Shaders, (ConstantEntry Entry, ValueSource Source)[] VsSources, (ConstantEntry Entry, ValueSource Source)[] PsSources)
{
    /// <summary>What the vertex shader needs of <see cref="EffectInstance.Values"/>.</summary>
    public ConstantEntry[] VsTextureValues { get; init; } = [];

    public ConstantEntry[] PsTextureValues { get; init; } = [];

    private readonly bool _hasStateParameters = Pass.RenderStates.Settings.Any(setting => setting.Parameter is not null);
    private readonly Dictionary<RenderStates, RenderStates> _states = new(ReferenceEqualityComparer.Instance);

    /// <summary>For the draw that is being prepared, here only to be used again; the same is true for the next two.</summary>
    public ConstantValues VsValues { get; } = (Shaders?.VsConstants ?? ConstantLayout.Empty).CreateValues();

    public ConstantValues PsValues { get; } = (Shaders?.PsConstants ?? ConstantLayout.Empty).CreateValues();

    /// <summary>One for each of <see cref="ShaderPair.Textures"/>.</summary>
    public GpuTexture?[] Textures { get; } = new GpuTexture?[Shaders?.Textures.Length ?? 0];

    private readonly Dictionary<(MmdPass Pass, bool IsAccessory, bool HasMipmaps), SamplerStates[]> _samplers = [];

    /// <summary>
    /// In the same order. What the effect does not say is as MMD has left it, recorded for its first three samplers; the others have the values of Direct3D 9. In the first one of them MMD has the depth from the light
    /// while it draws with self shadow, and the toon image of a model while it draws without.
    /// </summary>
    public SamplerStates[] Samplers(MmdPass pass, bool isAccessory, bool hasMipmaps)
    {
        if (!_samplers.TryGetValue((pass, isAccessory, hasMipmaps), out var samplers))
        {
            samplers = MakeSamplers(pass, isAccessory);
            _samplers.Add((pass, isAccessory, hasMipmaps), samplers = hasMipmaps ? samplers : WithoutMipmaps(samplers));
        }

        return samplers;
    }

    // By itself, as what it hands to Select would otherwise take memory for every draw.
    private SamplerStates[] MakeSamplers(MmdPass pass, bool isAccessory) => [.. (Shaders?.Textures ?? []).Select(slot => slot.States.Over(slot switch
    {
        { Stage: ShaderStage.Vertex } or { SamplerRegister: >= 3 } => OfDirect3D,
        { SamplerRegister: 0 } when pass == MmdPass.ObjectSs => OfShadowMap,
        { SamplerRegister: 0 } when pass == MmdPass.Object && !isAccessory => OfToon,
        _ => OfMmd,
    }, slot.Said))];

    private static readonly SamplerStates OfDirect3D = SamplerStates.Default with { MaxAnisotropy = 1 };
    private static readonly SamplerStates OfMmd = new() { MagFilter = D3D9Filter.Anisotropic, MinFilter = D3D9Filter.Anisotropic, MipFilter = D3D9Filter.Anisotropic, MaxAnisotropy = 16 };
    private static readonly SamplerStates OfToon = OfMmd with { AddressU = D3D9Address.Clamp, AddressV = D3D9Address.Clamp };
    private static readonly SamplerStates OfShadowMap = new()
    {
        AddressU = D3D9Address.Clamp, AddressV = D3D9Address.Clamp, AddressW = D3D9Address.Clamp, MagFilter = D3D9Filter.Linear, MinFilter = D3D9Filter.Linear, MaxAnisotropy = 16,
    };

    /// <summary>For each of <see cref="ShaderPair.Textures"/>, whether it is one of the material that is drawn.</summary>
    public bool[] HasMaterialTexture { get; init; } = [];

    /// <summary>
    /// For ミップマップ off: the textures of materials are read from their finest level, whatever the effect says. As recorded for the standard drawing (mip_off), there is no anisotropy either.
    /// ASSUMED that this is the same for effects.
    /// </summary>
    private SamplerStates[] WithoutMipmaps(SamplerStates[] samplers) => [.. samplers.Select((sampler, i) => !HasMaterialTexture[i] ? sampler : sampler with
    {
        MipFilter = D3D9Filter.None, MinFilter = sampler.MinFilter == D3D9Filter.Anisotropic ? D3D9Filter.Linear : sampler.MinFilter,
    })];

    /// <summary>The states of a draw.</summary>
    /// <param name="start">What MMD has set before; one of a few objects that are used again and again.</param>
    public RenderStates StatesFor(RenderStates start, EffectProgram program, DrawState draw)
    {
        if (_hasStateParameters)
        {
            return Apply(Pass, start, program, draw);
        }

        if (!_states.TryGetValue(start, out var states))
        {
            _states.Add(start, states = Pass.RenderStates.Apply(start));
        }

        return states;

        static RenderStates Apply(FxPass pass, RenderStates start, EffectProgram program, DrawState draw) =>
            pass.RenderStates.Apply(start, name =>
            {
                Span<float> numbers = stackalloc float[SemanticBinder.MaxNumbers];
                return program.Value(name, draw, numbers) > 0 ? numbers[0] : null;
            });
    }
}
