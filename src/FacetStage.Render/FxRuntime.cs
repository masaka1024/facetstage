using System.Collections.Concurrent;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;
using Vortice.Direct3D;

namespace FacetStage.Render;

/// <summary>An effect failed while it was drawing.</summary>
internal sealed class EffectFailure(EffectInstance instance, Exception inner) : Exception(inner.Message, inner)
{
    public EffectInstance Instance { get; } = instance;
}

/// <summary>Where a post effect wants everything else to be drawn, and how its script would clear it.</summary>
internal readonly record struct ScreenContents(RenderTargets Targets, Vector4 ClearColor, float ClearDepth);

/// <summary>Runs techniques with their scripts. Used again for each frame, and what it needs for a technique for the next one.</summary>
/// <param name="standard">Draws the passes that have no shaders of their own.</param>
internal sealed class FxRuntime(Gpu gpu, FrameMeshes meshes, EffectInstance standard) : IDisposable
{
    /// <summary>MME gives no limit; more would only hang the program.</summary>
    private const int MostLoops = 1024;

    /// <summary>How often all loops of a technique together go back to their start, as those inside others multiply.</summary>
    private const int MostRounds = 16 * MostLoops;

    /// <summary>There are only a few, and what is made of them is kept by them.</summary>
    private static readonly ConcurrentDictionary<(MmdPass Pass, MaterialFlags Flags, bool Antialias, bool HasSelfShadow, bool IsTransparent, bool IsAdditive, bool IsWireframe), RenderStates> KnownStartStates = [];

    /// <summary>The same for those that have lines, but filled.</summary>
    private static readonly ConcurrentDictionary<RenderStates, RenderStates> FilledStates = new(ReferenceEqualityComparer.Instance);

    private readonly GpuTexture?[] _colors = new GpuTexture?[PipelineCache.MaxTargets];
    private readonly FrameMeshes _meshes = meshes;
    private readonly EffectInstance _standard = standard;

    /// <summary>All combinations of targets that scripts have set so far, so that each is made once.</summary>
    private readonly Dictionary<(RenderSurface?, RenderSurface?, RenderSurface?, RenderSurface?, GpuTexture?), RenderTargets> _combinations = [];

    /// <summary>
    /// For each depth buffer with several samples one without, for the textures without antialiasing that scripts draw to while it is set. It is cleared
    /// together with that one, and is empty of what was drawn with several samples.
    /// </summary>
    private readonly Dictionary<GpuTexture, SingleDepth> _singles = [];
    private (int Width, int Height) _depthSize;

    /// <summary>Those that run nothing at the moment. Several run at a time when a post effect lets the others draw.</summary>
    private readonly Stack<Script> _scripts = [];
    private CommandContext _context = null!;
    private FrameLog? _log;
    private RenderSurface? _shadowMap;
    private TargetCopies? _copies;
    private RenderTargets? _window;
    private RenderTargets? _bound;

    /// <summary>Null until a film shows them.</summary>
    private AxisLines? _axes;

    /// <summary>The number of the frame that is recorded, or was last.</summary>
    public int Frame { get; private set; }

    /// <summary>Is told when a frame hangs on what an effect has kept from the one before.</summary>
    public PictureWishes? Wishes { get; init; }

    /// <summary>To be called at the start of each recording.</summary>
    /// <param name="log">Null when nobody wants to know what was drawn.</param>
    /// <param name="shadowMap">What MMD itself has drawn from the light, or null.</param>
    /// <param name="copies">Is told what is drawn to; null when nobody wants to know.</param>
    /// <param name="window">What stands for MMD's window: its picture and its depth buffer. Null if nothing does.</param>
    /// <param name="depthSize">Of the largest texture without antialiasing that scripts draw to.</param>
    public void Begin(CommandContext context, FrameLog? log, RenderSurface? shadowMap, TargetCopies? copies, RenderTargets? window, (int Width, int Height) depthSize)
    {
        if (_depthSize != depthSize)
        {
            // The depth buffers without several samples are as large as was needed when they were made.
            ForgetTargets();
        }

        (_context, _log, _shadowMap, _copies, _window, _depthSize) = (context, log, shadowMap, copies, window, depthSize);
        _bound = null;
        Frame++;
    }

    /// <summary>To be called when targets were disposed, so that nothing refers to them any more.</summary>
    public void ForgetTargets()
    {
        _combinations.Clear();
        foreach (var single in _singles.Values)
        {
            single.Texture?.Dispose();
        }

        _singles.Clear();
    }

    public void Dispose() => ForgetTargets();

    /// <param name="Depth">What it was cleared to last.</param>
    private readonly record struct SingleDepth(GpuTexture? Texture, float Depth, uint Stencil);

    /// <summary>What MMD has set before it draws a material, as recorded.</summary>
    /// <param name="hasSelfShadow">Without self shadow MMD draws with fixed functions, and with some other states.</param>
    /// <param name="isTransparent">A material of a model that is not opaque.</param>
    /// <param name="isAdditive">The object is added to the picture.</param>
    /// <param name="isWireframe">See <see cref="FrameState.IsWireframe"/>. Only for what is seen of the object itself: the shadows are filled all the same, as recorded for that on the ground.</param>
    public static RenderStates StartStates(MmdPass pass, MaterialFlags flags, bool antialias, bool hasSelfShadow = true, bool isTransparent = false, bool isAdditive = false,
        bool isWireframe = false) =>
        KnownStartStates.GetOrAdd(
            (pass, flags & (MaterialFlags.DoubleSided | MaterialFlags.Edge), antialias, hasSelfShadow, isTransparent, isAdditive, isWireframe && pass is MmdPass.Object or MmdPass.ObjectSs),
            static key => MakeStartStates(key.Pass, key.Flags, key.Antialias, key.HasSelfShadow, key.IsTransparent, key.IsAdditive, key.IsWireframe));

    /// <summary>For what an effect draws on the whole screen while an object is drawn.</summary>
    private static RenderStates Filled(RenderStates start) =>
        start.FillMode == D3D9Fill.Solid ? start : FilledStates.GetOrAdd(start, static lines => lines with { FillMode = D3D9Fill.Solid });

    private static RenderStates MakeStartStates(MmdPass pass, MaterialFlags flags, bool antialias, bool hasSelfShadow, bool isTransparent, bool isAdditive, bool isWireframe)
    {
        var isDoubleSided = (flags & MaterialFlags.DoubleSided) != 0 || (pass == MmdPass.Object && !hasSelfShadow && isTransparent);
        var states = RenderStates.Default with
        {
            CullMode = isDoubleSided ? D3D9Cull.None : D3D9Cull.Ccw,
            FillMode = isWireframe ? D3D9Fill.Wireframe : D3D9Fill.Solid,
            AlphaBlendEnable = true,
            SrcBlend = D3D9Blend.SrcAlpha,
            DestBlend = D3D9Blend.InvSrcAlpha,
            SeparateAlphaBlendEnable = true,
            SrcBlendAlpha = D3D9Blend.One,
            DestBlendAlpha = D3D9Blend.Zero,
            BlendOpAlpha = D3D9BlendOp.Max,
            AlphaTestEnable = true,
            AlphaRef = 1,
            AlphaFunc = D3D9Compare.GreaterEqual,
            StencilEnable = true,
            StencilPass = D3D9StencilOp.Replace,
            StencilRef = 1,
            StencilMask = 255,
            MultisampleAntialias = antialias,
        };
        return pass switch
        {
            MmdPass.ZPlot => states with { AlphaBlendEnable = false, CullMode = (flags & MaterialFlags.Edge) != 0 ? D3D9Cull.None : D3D9Cull.Ccw },
            MmdPass.Edge => states with { DestBlend = isAdditive ? D3D9Blend.One : states.DestBlend, CullMode = D3D9Cull.Cw, ZFunc = hasSelfShadow ? states.ZFunc : D3D9Compare.Less },

            // Each pixel gets the shadow once: it is only drawn where the stencil is still below 2.
            MmdPass.Shadow => states with { CullMode = D3D9Cull.None, ZFunc = D3D9Compare.Less, StencilFunc = D3D9Compare.Greater, StencilRef = 2 },
            _ => states with { DestBlend = isAdditive ? D3D9Blend.One : states.DestBlend },
        };
    }

    /// <summary>The same for an effect that draws the screen.</summary>
    public static RenderStates ScreenStartStates { get; } = StartStates(MmdPass.Object, MaterialFlags.None, false) with { StencilEnable = false };

    public void Clear(RenderTargets targets, ClearParts parts, Vector4 color, float depth = 1, int stencil = 0)
    {
        Bind(targets);
        parts &= targets.Depth is null ? ClearParts.Target : ClearParts.All;
        _context.Clear(parts, color, depth, (uint)stencil, RenderStates.Default);
        if (targets.Depth is { Samples: > 1 } buffer && (parts & (ClearParts.Depth | ClearParts.Stencil)) != 0)
        {
            ClearSingle(buffer, parts, depth, (uint)stencil);
        }

        _log?.Add(new LogClear(Textures(targets), targets.Depth, parts, color, depth, stencil));
        if ((parts & ClearParts.Target) != 0)
        {
            Touch(targets);
        }
    }

    /// <summary>MMD's axes and lines of the floor. They are not in the log.</summary>
    public void DrawAxes(RenderTargets targets, Matrix4x4 viewProjection)
    {
        Bind(targets);
        (_axes ??= new AxisLines()).Draw(_context, viewProjection, targets.Size);
        Touch(targets);
    }

    /// <summary>What stands behind the scene. As the axes it is not in the log.</summary>
    public void DrawBackdrop(RenderTargets targets, Backdrop backdrop)
    {
        Bind(targets);
        backdrop.Draw(_context, targets.Size);
        Touch(targets);
    }

    /// <summary>
    /// Empties a depth buffer that is larger than its target: a clear with that target would leave the rest as the last frame
    /// left it. MMD does not do this, so it is not in the log.
    /// </summary>
    public void ClearBeside(RenderTargets targets)
    {
        if (targets.Depth is { } depth && new Vector2(depth.Width, depth.Height) != targets.Size)
        {
            _context.SetTargets(depth);
            _context.Clear(ClearParts.Depth | ClearParts.Stencil, default, states: RenderStates.Default);
            _bound = null;
            if (depth.Samples > 1)
            {
                ClearSingle(depth, ClearParts.Depth | ClearParts.Stencil, 1, 0);
            }
        }
    }

    /// <summary>All of it, whatever the size of the targets.</summary>
    private void ClearSingle(GpuTexture buffer, ClearParts parts, float depth, uint stencil)
    {
        var known = _singles.GetValueOrDefault(buffer, new SingleDepth(null, 1, 0));
        known = new SingleDepth(
            known.Texture, (parts & ClearParts.Depth) != 0 ? depth : known.Depth, (parts & ClearParts.Stencil) != 0 ? stencil : known.Stencil);
        _singles[buffer] = known;
        if (known.Texture is { } single)
        {
            _context.SetTargets(single);
            _context.Clear(parts & ~ClearParts.Target, default, depth, stencil, RenderStates.Default);
            _bound = null;
        }
    }

    /// <summary>The one without several samples; it is made when it is needed for the first time.</summary>
    private GpuTexture SingleOf(GpuTexture buffer)
    {
        var known = _singles.GetValueOrDefault(buffer, new SingleDepth(null, 1, 0));
        if (known.Texture is { } single)
        {
            return single;
        }

        single = gpu.CreateDepth(Math.Max(buffer.Width, _depthSize.Width), Math.Max(buffer.Height, _depthSize.Height), buffer.Format);
        _singles[buffer] = known with { Texture = single };
        _context.SetTargets(single);
        _context.Clear(ClearParts.Depth | ClearParts.Stencil, default, known.Depth, known.Stencil, RenderStates.Default);
        _bound = null;
        return single;
    }

    /// <summary>Runs one technique for one material, or for the screen. Afterwards nothing it has set counts any more.</summary>
    /// <param name="outer">What is drawn to as long as the script does not say otherwise.</param>
    /// <param name="external">Draws everything else, for the command ScriptExternal of post effects.</param>
    /// <exception cref="EffectFailure">Part of the technique may already be drawn.</exception>
    public void Run(DrawItem item, DrawState draw, RenderTargets outer, RenderStates start, Action<ScreenContents>? external = null)
    {
        try
        {
            var script = _scripts.TryPop(out var known) ? known : new Script(this);
            script.Run(item, draw, outer, start, external);
            script.Clear();
            _scripts.Push(script);
        }
        catch (Exception error) when (GpuException.IsAboutContent(error))
        {
            throw new EffectFailure(item.Effect, error);
        }
    }

    private static GpuTexture?[] Textures(RenderTargets targets) => [.. targets.Colors.Select(color => color?.Target)];

    /// <param name="isMixed">What was in them counts for what is there now.</param>
    /// <returns>Whether what is there now hangs on the picture before, as far as can be known.</returns>
    private bool Touch(RenderTargets targets, bool isMixed = false)
    {
        var isFromPast = false;
        foreach (var color in targets.Colors)
        {
            if (color is not null)
            {
                if (color.WrittenIn != Frame)
                {
                    // Without mixing the same pixels get the same colours again, and the others stay as they are.
                    isFromPast |= Write(color, isMixed);
                }

                color.Touch();
                _copies?.Changed(color.Target);
            }
        }

        return isFromPast;
    }

    /// <summary>For the first time in this picture. What was read of it before was from the picture before.</summary>
    /// <returns>Whether that counts for what is there now.</returns>
    private bool Write(RenderSurface color, bool isMixed)
    {
        var isFromPast = isMixed || color.ReadIn == Frame;
        if (Wishes is not null && isFromPast)
        {
            Wishes.Past = true;
        }

        color.WrittenIn = Frame;
        return isFromPast;
    }

    /// <summary>From one set of targets to the next, slot by slot.</summary>
    private void Leave(RenderTargets old, RenderTargets next)
    {
        if (_copies is null)
        {
            return;
        }

        for (var i = 0; i < old.Colors.Length; i++)
        {
            if (old.Colors[i] is { } color && color != next.Colors[i])
            {
                _copies.Leave(color.Target);
            }
        }
    }

    /// <summary>Averages the samples of the first target of one set into that of another.</summary>
    public void Resolve(RenderTargets source, RenderTargets destination)
    {
        _context.Resolve(source.Colors[0]!.Target, destination.Colors[0]!.Target);
        destination.Colors[0]!.Touch();
        if (destination.Colors[0]!.WrittenIn != Frame)
        {
            Write(destination.Colors[0]!, isMixed: false);
        }

        _copies?.Changed(destination.Colors[0]!.Target);
        _copies?.Leave(destination.Colors[0]!.Target);
    }

    private void Bind(RenderTargets targets)
    {
        if (!ReferenceEquals(_bound, targets))
        {
            if (_bound is not null)
            {
                Leave(_bound, targets);
            }

            for (var i = 0; i < _colors.Length; i++)
            {
                _colors[i] = targets.Colors[i]?.Target;
            }

            _context.SetTargets(targets.Depth, _colors);
            _bound = targets;
        }
    }

    /// <summary>
    /// The targets as a draw gets them. MMD's window has 8 samples, also with antialiasing off, and a depth buffer from an effect
    /// has one. Direct3D 9 does not define what a draw with both does; we let nothing come into the
    /// depth buffer. So it is recorded for scene3, where ray-mmd, which marks skin for its scattering that way, therefore scatters
    /// nothing. In the recording of check_ray_mat it does in 7524 pixels, the same in two runs, and we do not know by what rule.
    /// </summary>
    /// <remarks>
    /// A texture without antialiasing cannot be drawn to together with a depth buffer that has several samples; it gets one of its own,
    /// so that its triangles hide each other as they do without antialiasing.
    /// </remarks>
    private RenderTargets Usable(RenderTargets targets)
    {
        if (_window is { } window && targets.Colors[0] == window.Colors[0] && targets.Depth != window.Depth)
        {
            return Combine(targets.Colors, null);
        }

        return targets.Depth is { Samples: > 1 } depth && FirstColor(targets) is { Target.Samples: 1 } ? Combine(targets.Colors, SingleOf(depth)) : targets;
    }

    private static RenderSurface? FirstColor(RenderTargets targets)
    {
        foreach (var color in targets.Colors)
        {
            if (color is not null)
            {
                return color;
            }
        }

        return null;
    }

    /// <summary>These targets together, always the same object for the same ones.</summary>
    /// <param name="colors">As many as there can be.</param>
    private RenderTargets Combine(ReadOnlySpan<RenderSurface?> colors, GpuTexture? depth)
    {
        var key = (colors[0], colors[1], colors[2], colors[3], depth);
        if (!_combinations.TryGetValue(key, out var targets))
        {
            _combinations.Add(key, targets = new RenderTargets(colors.ToArray(), depth));
        }

        return targets;
    }

    /// <summary>One technique while it runs: what its script has set so far.</summary>
    private sealed class Script(FxRuntime runtime)
    {
        /// <summary>The loops that are not done yet, the innermost last.</summary>
        private readonly List<Loop> _loops = [];
        private int _rounds;
        private EffectInstance _instance = null!;
        private PreparedTechnique _technique = null!;
        private PreparedTechnique? _standard;
        private DrawState _draw = null!;
        private RenderTargets _outer = null!;
        private RenderStates _start = null!;
        private Action<ScreenContents>? _external;
        private RenderTargets _targets = null!;
        private Vector4 _clearColor;
        private float _clearDepth;
        private int _clearStencil;

        /// <summary>For one that waits to be used again: it must not keep anything of the scene.</summary>
        public void Clear() => (_instance, _technique, _standard, _draw, _outer, _targets, _external) = (null!, null!, null, null!, null!, null!, null);

        public void Run(DrawItem item, DrawState draw, RenderTargets outer, RenderStates start, Action<ScreenContents>? external)
        {
            (_instance, _technique, _standard, _draw, _outer, _start, _external) = (item.Effect, item.Technique, item.Standard, draw, outer, start, external);
            (_targets, _clearColor, _clearDepth, _clearStencil) = (outer, default, 1, 0);
            RunAll();
            runtime.Leave(_targets, _outer);
        }

        private void RunAll()
        {
            if (_technique.Script is null)
            {
                foreach (var pass in _technique.Passes)
                {
                    Run(pass);
                }

                return;
            }

            _loops.Clear();
            _rounds = 0;
            for (var i = 0; ; i++)
            {
                if (i >= _technique.Script.Length)
                {
                    // A loop without an end reaches to the end of the script (chosen).
                    if (_loops.Count == 0)
                    {
                        return;
                    }

                    i = EndRound(i);
                    continue;
                }

                var command = _technique.Script[i];
                switch (command.Op)
                {
                    case ScriptOp.LoopByCount:
                        if (Count(command.Argument) is > 0 and var count)
                        {
                            _loops.Add(new Loop(i, 0, count));
                        }
                        else
                        {
                            i = _technique.LoopEnds[i];
                        }

                        break;
                    case ScriptOp.LoopEnd:
                        i = EndRound(i);
                        break;
                    case ScriptOp.LoopGetIndex when _loops.Count > 0:
                        if (_instance.Program.FindParam(command.Argument) is { } parameter)
                        {
                            _draw.SetLoopIndex(parameter.Name, _loops[^1].Index);
                        }
                        else
                        {
                            _instance.Program.Warn($"スクリプトのパラメーター「{command.Argument}」がありません。LoopGetIndex を無視します。");
                        }

                        break;
                    case ScriptOp.LoopGetIndex:
                        _instance.Program.Warn("LoopGetIndex は LoopByCount と LoopEnd の間でだけ使えます。無視します。");
                        break;
                    case ScriptOp.Pass:
                        if (FindPass(command.Argument) is { } pass)
                        {
                            Run(pass);
                        }

                        break;
                    case ScriptOp.ScriptExternal when _external is not null:
                        _external(new ScreenContents(CurrentTargets(), _clearColor, _clearDepth));
                        break;
                    case ScriptOp.ScriptExternal or ScriptOp.Draw:
                        _instance.Program.Warn($"命令 {command.Op} はここでは使えません。無視します。");
                        break;
                    default:
                        Run(command);
                        break;
                }
            }
        }

        /// <param name="Start">Where in the script its LoopByCount is.</param>
        private readonly record struct Loop(int Start, int Index, int Count);

        /// <summary>At a LoopEnd: where the script goes on, behind the returned command.</summary>
        private int EndRound(int end)
        {
            if (_loops.Count == 0)
            {
                _instance.Program.Warn("LoopEnd に合う LoopByCount がありません。無視します。");
                return end;
            }

            var loop = _loops[^1];
            if (loop.Index + 1 < loop.Count)
            {
                if (++_rounds < MostRounds)
                {
                    _loops[^1] = loop with { Index = loop.Index + 1 };
                    return loop.Start;
                }

                _instance.Program.Warn($"スクリプトのくり返しが、重なったものを合わせて{MostRounds}回を超えます。そこでやめます。");
            }

            _loops.RemoveAt(_loops.Count - 1);

            // Without a LoopEnd the script is over for the loops around it as well.
            return end >= _technique.Script!.Length ? end - 1 : end;
        }

        /// <summary>How often a loop runs. What is no number is 0, and of a fraction the whole part counts (chosen).</summary>
        private int Count(string name)
        {
            var count = Value(name).X;
            if (count > MostLoops)
            {
                _instance.Program.Warn($"LoopByCount の回数「{name}」が{MostLoops}を超えています。{MostLoops}回にします。");
                return MostLoops;
            }

            return count >= 1 ? (int)count : 0;
        }

        private void Run(PreparedPass pass)
        {
            if (pass.Script is null)
            {
                Draw(pass, false);
                return;
            }

            foreach (var command in pass.Script)
            {
                switch (command.Op)
                {
                    case ScriptOp.Draw when command.Argument.Equals("Buffer", StringComparison.OrdinalIgnoreCase):
                        Draw(pass, true);
                        break;
                    case ScriptOp.Draw:
                        Draw(pass, false);
                        break;
                    case ScriptOp.ScriptExternal or ScriptOp.Pass or ScriptOp.LoopByCount or ScriptOp.LoopEnd or ScriptOp.LoopGetIndex:
                        _instance.Program.Warn($"パスのスクリプトに命令 {command.Op} は使えません。無視します。");
                        break;
                    default:
                        Run(command);
                        break;
                }
            }
        }

        /// <summary>The commands that may stand in both kinds of script.</summary>
        private void Run(ScriptCommand command)
        {
            switch (command.Op)
            {
                case ScriptOp.RenderColorTarget:
                    SetColor(command);
                    break;
                case ScriptOp.RenderDepthStencilTarget:
                    if (command.Argument.Length == 0)
                    {
                        _targets = runtime.Combine(_targets.Colors, _outer.Depth);
                    }
                    else if (FindTarget(command.Argument, target => target.Depth) is { } depth)
                    {
                        _targets = runtime.Combine(_targets.Colors, depth);
                    }

                    break;
                case ScriptOp.ClearSetColor:
                    _clearColor = Value(command.Argument);
                    break;
                case ScriptOp.ClearSetDepth:
                    _clearDepth = Value(command.Argument).X;
                    break;
                case ScriptOp.ClearSetStencil:
                    _clearStencil = (int)Value(command.Argument).X;
                    break;
                case ScriptOp.Clear:
                    // As recorded, "Depth" also clears the stencil.
                    var parts = command.Argument.Equals("Depth", StringComparison.OrdinalIgnoreCase) ? ClearParts.Depth | ClearParts.Stencil : ClearParts.Target;
                    runtime.Clear(CurrentTargets(), parts, _clearColor, _clearDepth, _clearStencil);
                    break;
            }
        }

        private void SetColor(ScriptCommand command)
        {
            Span<RenderSurface?> colors = [_targets.Colors[0], _targets.Colors[1], _targets.Colors[2], _targets.Colors[3]];
            if (command.Argument.Length == 0)
            {
                colors[command.Index] = command.Index == 0 ? _outer.Colors[0] : null;
            }
            else if (FindTarget(command.Argument, target => target.Color) is { } color)
            {
                colors[command.Index] = color;
            }

            var next = runtime.Combine(colors, _targets.Depth);
            runtime.Leave(_targets, next);
            _targets = next;
        }

        /// <summary>
        /// What is set when it is needed. In D3D9 setting a target that is already in another slot fails, which leaves the slot
        /// empty (measured). Only looked at here, as two targets that change places are the same for a moment.
        /// </summary>
        private RenderTargets CurrentTargets()
        {
            for (var i = 1; i < _targets.Colors.Length; i++)
            {
                if (_targets.Colors[i] is { } color && Array.IndexOf(_targets.Colors, color) < i)
                {
                    _instance.Program.Warn($"スクリプトが同じ描画先を2か所に設定しています。RenderColorTarget{i} は使いません。");
                    Span<RenderSurface?> colors = [_targets.Colors[0], _targets.Colors[1], _targets.Colors[2], _targets.Colors[3]];
                    colors[i] = null;
                    _targets = runtime.Combine(colors, _targets.Depth);
                }
            }

            return _targets;
        }

        private T? FindTarget<T>(string name, Func<EffectTarget, T?> part) where T : class
        {
            var parameter = _instance.Program.FindParam(name);
            var result = parameter is not null && _instance.Targets.TryGetValue(parameter.Name, out var target) ? part(target) : null;
            if (result is null)
            {
                _instance.Program.Warn($"スクリプトの描画先「{name}」がありません。その命令を無視します。");
            }

            return result;
        }

        private PreparedPass? FindPass(string name)
        {
            var result = Find(StringComparison.Ordinal) ?? Find(StringComparison.OrdinalIgnoreCase);
            if (result is null)
            {
                _instance.Program.Warn($"スクリプトのパス「{name}」がありません。その命令を無視します。");
            }

            return result;

            PreparedPass? Find(StringComparison comparison)
            {
                foreach (var pass in _technique.Passes)
                {
                    if (pass.Pass.Name.Equals(name, comparison))
                    {
                        return pass;
                    }
                }

                return null;
            }
        }

        /// <summary>What a parameter does not have is 0.</summary>
        private Vector4 Value(string name)
        {
            Span<float> numbers = stackalloc float[SemanticBinder.MaxNumbers];
            numbers.Clear();
            if (_instance.Program.Value(name, _draw, numbers) == 0)
            {
                _instance.Program.Warn($"スクリプトのパラメーター「{name}」がありません。0とします。");
            }

            return new Vector4(numbers);
        }

        private void Draw(PreparedPass pass, bool isBuffer)
        {
            if (!isBuffer && (_draw.State.Model.Vertices.Length == 0 || _draw.ModelMaterial.IndexCount == 0))
            {
                return;
            }

            if (pass.Shaders is not null)
            {
                Draw(pass, _instance, pass, pass.Shaders, isBuffer);
            }
            else if (isBuffer)
            {
                _instance.Program.Warn($"パス「{pass.Pass.Name}」は Draw=Buffer なのにシェーダーがありません。何も描きません。");
            }
            else if (_standard is not null)
            {
                foreach (var usual in _standard.Passes)
                {
                    Draw(pass, runtime._standard, usual, usual.Shaders!, false);
                }
            }
        }

        /// <param name="named">Has the render states.</param>
        /// <param name="instance">The effect the shaders are from.</param>
        /// <param name="pass">Has the shaders and what they read.</param>
        private void Draw(PreparedPass named, EffectInstance instance, PreparedPass pass, ShaderPair shaders, bool isBuffer)
        {
            var context = runtime._context;
            _draw.AskedForElapsed = false;
            var states = named.StatesFor(isBuffer ? Filled(_start) : _start, _instance.Program, _draw);
            var samplers = _draw.Frame.HasMipmaps ? pass.Samplers : pass.SamplersWithoutMipmaps;
            CurrentTargets();

            // Reading may resolve or copy, so it comes before anything is set for the draw.
            var slots = shaders.Textures;
            for (var i = 0; i < slots.Length; i++)
            {
                pass.Textures[i] = Read(instance, slots[i]);
            }

            runtime.Bind(runtime.Usable(_targets));
            var layout = ObjectMesh.Body;
            if (isBuffer)
            {
                context.SetVertices<float>(ObjectMesh.Screen);
            }
            else
            {
                layout = runtime._meshes.Set(context, _draw);
            }

            context.SetPipeline(shaders, states, layout);
            for (var i = 0; i < slots.Length; i++)
            {
                context.SetTexture(slots[i].Stage, slots[i].TextureRegister, pass.Textures[i], samplers[i].SrgbTexture);
                context.SetSampler(slots[i].Stage, slots[i].SamplerRegister, samplers[i]);
            }

            var vsConstants = SetConstants(instance, ShaderStage.Vertex, shaders.VsConstants, pass.VsValues, pass.VsSources, pass.VsTextureValues);
            var psConstants = SetConstants(instance, ShaderStage.Pixel, shaders.PsConstants, pass.PsValues, pass.PsSources, pass.PsTextureValues);
            if (shaders.HasAlphaTest)
            {
                context.SetConstants(ShaderStage.Pixel, PassBridge.AlphaTestRegister, PassBridge.AlphaTestConstants(states));
            }

            var material = _draw.ModelMaterial;
            if (isBuffer)
            {
                context.Draw(PrimitiveTopology.TriangleFan, 4);
            }
            else
            {
                context.DrawIndexed(PrimitiveTopology.TriangleList, material.IndexCount, material.IndexStart);
            }

            if (_draw.AskedForElapsed)
            {
                _instance.ElapsedIn = runtime.Frame;
            }

            if (runtime.Touch(_targets, states.AlphaBlendEnable))
            {
                _instance.PastIn = runtime.Frame;
            }

            if (runtime._log is { } log)
            {
                Log(log, named, pass, samplers, shaders, isBuffer, states, vsConstants.ToArray(), psConstants.ToArray());
            }
        }

        private void Log(FrameLog log, PreparedPass named, PreparedPass pass, SamplerStates[] samplers, ShaderPair shaders, bool isBuffer, RenderStates states, byte[] vsConstants, byte[] psConstants)
        {
            var isPost = _external is not null;
            var material = _draw.ModelMaterial;
            log.Add(new LogDraw(
                Textures(_targets), _targets.Depth, isBuffer, isPost ? 0 : _draw.Object + 1, isPost ? -1 : _draw.Material,
                isPost ? 0 : _draw.Pass switch { MmdPass.Object => 1, MmdPass.ObjectSs => 2, MmdPass.Shadow => 3, MmdPass.Edge => 4, _ => 5 },
                _instance.Program.Name, _technique.Name, named.Pass.Name, isBuffer ? 2 : material.IndexCount / 3, isBuffer ? 4 : _draw.State.Model.Vertices.Length,
                isBuffer ? 0 : material.IndexStart, states, shaders, vsConstants, psConstants,
                [.. shaders.Textures.Index().Where(entry => entry.Item.Stage == ShaderStage.Pixel)
                    .Select(entry => (entry.Item.SamplerRegister, pass.Textures[entry.Index], samplers[entry.Index]))]));
        }

        private GpuTexture? Read(EffectInstance instance, TextureSlot slot)
        {
            var texture = instance.Find(slot, _draw, runtime._shadowMap, out var surface);
            if (surface is not null && surface.WrittenIn != runtime.Frame)
            {
                surface.ReadIn = runtime.Frame;
            }

            return surface?.Read(runtime._context, _targets.Colors.Contains(surface)) ?? texture;
        }

        /// <summary>The bytes are good until the pass is drawn again.</summary>
        private ReadOnlySpan<byte> SetConstants(
            EffectInstance instance, ShaderStage stage, ConstantLayout layout, ConstantValues values, (ConstantEntry Entry, ValueSource Source)[] sources, ConstantEntry[] textureValues)
        {
            if (layout.Size == 0)
            {
                return [];
            }

            values.Reset();
            Span<float> numbers = stackalloc float[SemanticBinder.MaxNumbers];
            foreach (var (entry, source) in sources)
            {
                entry.Write(values, numbers[..source(_draw, numbers)]);
            }

            foreach (var entry in textureValues)
            {
                // Without them it keeps the value of the file; the user has heard why.
                if (instance.Values.TryGetValue(entry.Name, out var known))
                {
                    entry.Write(values, known);
                }
            }

            foreach (var (name, index) in _draw.LoopIndices)
            {
                numbers[0] = index;
                layout.Find(name)?.Write(values, numbers[..1]);
            }

            var bytes = values.FinishHere();
            if (values.HasNonFinite)
            {
                _instance.Program.Warn("無限大か計算できない値のパラメーターがあります。MMDと違う絵になることがあります。");
            }

            runtime._context.SetConstants(stage, layout.Register, bytes);
            return bytes;
        }
    }
}
