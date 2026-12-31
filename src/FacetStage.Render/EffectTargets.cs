using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>
/// The textures all effects of a scene draw to. When the scene changes, those that are still wanted in the same way stay, with what is in them.
/// </summary>
/// <param name="forget">Called when some were released.</param>
internal sealed class EffectTargets(Gpu gpu, Action forget) : IDisposable
{
    /// <summary>Two long and narrow textures must not cost gigabytes. No window of MMD is larger.</summary>
    private const int MaxDepthSize = 4096;

    private readonly Dictionary<(EffectInstance Instance, string Name), EffectTarget> _own = [];

    /// <summary>MME shares what has the same name and the same semantic; that one is in capitals here.</summary>
    private readonly Dictionary<(string Name, string Semantic), EffectTarget> _shared = [];
    private readonly HashSet<EffectTarget> _scripted = [];

    /// <summary>One texture that an effect declares, and what it asks for.</summary>
    private sealed record Declaration(EffectInstance Instance, FxParam Parameter, TargetSpec Spec)
    {
        public bool IsAnnotated => Parameter.Annotations.Length > 0;

        public (string Name, string Semantic) SharedKey => (Parameter.Name, Parameter.Semantic.ToUpperInvariant());
    }

    private IEnumerable<EffectTarget> All => _own.Values.Concat(_shared.Values);

    /// <summary>
    /// Releases what these effects do not want any more, makes what they lack, and tells each its textures. After an error it can be called
    /// again; what was made by then is used.
    /// </summary>
    /// <returns>The first effect that asks for something impossible, or null. It has to be called again without that one.</returns>
    public (EffectInstance Instance, GpuException Error)? Fit(IReadOnlyList<EffectInstance> instances, int screenWidth, int screenHeight)
    {
        var declarations = new List<Declaration>();
        foreach (var instance in instances)
        {
            instance.Targets.Clear();
            try
            {
                declarations.AddRange(instance.Program.Fx.Params.Where(EffectTarget.IsTarget)
                    .Select(parameter => new Declaration(instance, parameter, TargetSpec.Read(parameter, screenWidth, screenHeight, instance.Program.Warn))));
            }
            catch (GpuException error) when (GpuException.IsAboutContent(error))
            {
                return (instance, error);
            }
        }

        var own = new Dictionary<(EffectInstance, string), Declaration>();
        foreach (var declaration in declarations.Where(declaration => !declaration.Parameter.Shared))
        {
            // A name that stands there twice is an error only the compiler finds.
            own.TryAdd((declaration.Instance, declaration.Parameter.Name), declaration);
        }

        var shared = declarations.Where(declaration => declaration.Parameter.Shared).GroupBy(declaration => declaration.SharedKey).ToDictionary(group => group.Key, Decide);

        // First out with the old ones: old and new together may not fit into the memory.
        var before = _own.Count + _shared.Count;
        Release(_own, own);
        Release(_shared, shared);
        if (_own.Count + _shared.Count < before)
        {
            forget();
            gpu.Flush();
        }

        foreach (var declaration in declarations)
        {
            try
            {
                declaration.Instance.Targets[declaration.Parameter.Name] = declaration.Parameter.Shared
                    ? Find(_shared, declaration.SharedKey, shared[declaration.SharedKey])
                    : Find(_own, (declaration.Instance, declaration.Parameter.Name), declaration);
            }
            catch (GpuException error) when (GpuException.IsAboutContent(error))
            {
                return (declaration.Parameter.Shared ? shared[declaration.SharedKey].Instance : declaration.Instance, error);
            }
        }

        _scripted.Clear();
        foreach (var instance in instances)
        {
            _scripted.UnionWith(instance.Program.ScriptedTargets.Select(instance.Targets.GetValueOrDefault).OfType<EffectTarget>());
        }

        return null;
    }

    /// <summary>
    /// The size a depth buffer of MMD needs so that scripts can draw to all of any of their textures while it is set. MMD's is
    /// as large as its window, larger than the picture. Here the size of the picture must not decide what an effect draws.
    /// </summary>
    /// <param name="samples">Textures with another number of samples cannot use it anyway.</param>
    public (int Width, int Height) DepthSize(int width, int height, int samples)
    {
        foreach (var entry in _scripted)
        {
            if (entry.Color?.Target is { } target && target.Samples == samples)
            {
                width = Math.Max(width, Math.Min(target.Width, MaxDepthSize));
                height = Math.Max(height, Math.Min(target.Height, MaxDepthSize));
            }
        }

        return (width, height);
    }

    public void TouchAll()
    {
        foreach (var target in All)
        {
            target.Color?.Touch();
        }
    }

    public void Dispose()
    {
        foreach (var target in All)
        {
            target.Dispose();
        }

        _own.Clear();
        _shared.Clear();
    }

    /// <summary>The first declaration with annotations decides about size and format.</summary>
    private static Declaration Decide(IEnumerable<Declaration> declarations)
    {
        var all = declarations.ToArray();
        var best = Array.Find(all, declaration => declaration.IsAnnotated) ?? all[0];
        foreach (var (instance, parameter, _) in all.Where(declaration => declaration.IsAnnotated && declaration.Spec != best.Spec))
        {
            instance.Program.Warn($"共有テクスチャ「{parameter.Name}」の大きさや形式が「{best.Instance.Program.Name}」と違います。先に読んだ方に合わせます。");
        }

        return best;
    }

    private static void Release<TKey>(Dictionary<TKey, EffectTarget> targets, Dictionary<TKey, Declaration> wanted) where TKey : notnull
    {
        foreach (var (key, target) in targets)
        {
            if (!wanted.TryGetValue(key, out var declaration) || !target.Fits(declaration.Parameter, declaration.Spec))
            {
                target.Dispose();
                targets.Remove(key);
            }
        }
    }

    private EffectTarget Find<TKey>(Dictionary<TKey, EffectTarget> targets, TKey key, Declaration declaration) where TKey : notnull
    {
        if (!targets.TryGetValue(key, out var target))
        {
            targets.Add(key, target = new EffectTarget(gpu, declaration.Parameter, declaration.Spec));
        }

        return target;
    }
}
