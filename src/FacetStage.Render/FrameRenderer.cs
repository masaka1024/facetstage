using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.ExceptionServices;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>
/// Draws frames like MMD with MME. What effects draw to keeps its contents from one frame to the next, so a still picture
/// needs a few frames until it no longer changes. Not for several threads.
/// </summary>
public sealed class FrameRenderer : IDisposable
{
    /// <summary>After so many frames a still picture no longer changes. The stage of the bundled samples, which shows itself in its screen, needs the fifth.</summary>
    public const int FramesUntilStill = 5;

    /// <summary>
    /// So often the first picture of a film is drawn before the one that is shown, when the stage's screen is seen: until it is still, screen in screen. With one less, frame 300
    /// of sample 2 had a white spot (worst block 59).
    /// </summary>
    private const int FirstDrawings = FramesUntilStill - 1;

    /// <summary>MMD's own, and with 美影. ASSUMED: the readme only says that this takes much of the memory of the graphics card.</summary>
    private const int ShadowMapSize = 2048, FineShadowMapSize = 4096;

    /// <summary>Between two looks whether effect files have changed, when somebody wants that.</summary>
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(0.5);

    private static readonly object NoFilm = new();

    private readonly Gpu _gpu;
    private readonly ShaderCache _cache;
    private readonly EffectCompiler? _compiler;
    private readonly CancellationToken _cancel;
    private readonly TextureFiles _textures;
    private readonly List<string> _warnings = [];
    private readonly FrameMeshes _meshes;
    private readonly FxRuntime _runtime;
    private readonly Frame _frame;

    /// <summary>The model files whose toons <see cref="WarnAboutTextures"/> has warned about, so that it is not said again in each frame.</summary>
    private readonly HashSet<(string File, bool IsUnknown)> _saidToons = [];
    private readonly EffectInstance _standard;
    private readonly FileWatch _watch;
    private readonly EffectWorld _world;
    private RenderTargets? _screen;
    private RenderTargets? _shadowMap;

    /// <summary>There was no room for the large one. It is not tried again with every frame, but when 美影 was off in between.</summary>
    private bool _lacksFineShadows;

    /// <summary>What accessories show that name screen.bmp, and the film it is of.</summary>
    private ScreenPicture? _picture;
    private object? _film = NoFilm;

    /// <summary>For <see cref="IsStill"/>: what the effects of the last picture have asked for, what it was to show, and how often that was drawn.</summary>
    private readonly PictureWishes _wishes = new();
    private readonly StillPicture _still = new();
    private FrameState? _asked;
    private int _drawnAlike;

    /// <summary>Null until a scene has something behind it.</summary>
    private Backdrop? _backdrop;

    /// <summary>Null until somebody edits.</summary>
    private Overlay? _overlays;

    /// <summary>For objects drawn with antialiasing to the ordinary target of a post effect.</summary>
    private RenderTargets? _antialiased;

    /// <param name="watchesFiles">
    /// For a window: effects are read again soon after they were saved. Not for pictures that are written to files, as the frame from which a change counts depends on the
    /// speed of the PC; without it no time gets into them, and every file is used as it was when it was needed first.
    /// </param>
    /// <param name="cancel">
    /// Ends the making of shaders, which can take a minute, and the reading of pictures before the next one. Then this constructor or a frame throws an <see cref="OperationCanceledException"/>, and nothing is left to do but to
    /// dispose this object.
    /// </param>
    public FrameRenderer(Gpu gpu, bool watchesFiles = false, CancellationToken cancel = default) : this(gpu, ShaderCache.Default, null, watchesFiles ? WatchInterval : null, cancel)
    {
    }

    /// <param name="compiler">Null for the usual one.</param>
    /// <param name="watchInterval">Null to look for changed files only in <see cref="LookForChanges"/>.</param>
    internal FrameRenderer(Gpu gpu, ShaderCache cache, EffectCompiler? compiler = null, TimeSpan? watchInterval = null, CancellationToken cancel = default)
    {
        _gpu = gpu;
        _cache = cache;
        _compiler = compiler;
        _cancel = cancel;
        _standard = new EffectInstance(ReadProgram(Path.Combine(AppContext.BaseDirectory, "Assets", "standard.fx"), hasMipmaps: true), -1);
        _watch = new FileWatch(watchInterval);
        _textures = new TextureFiles(gpu, Warn, _watch, cancel) { NotesOfEffects = Note };
        _meshes = new FrameMeshes(gpu);
        _runtime = new FxRuntime(gpu, _meshes, _standard) { Wishes = _wishes };
        _world = new EffectWorld(gpu, _standard, ReadProgram, _textures, _watch, Warn, Note, _runtime.ForgetTargets);
        _frame = new Frame(this);
        Values = new EffectValues(gpu);
    }

    /// <summary>What the last frame drew; empty without <see cref="KeepsLog"/>.</summary>
    public FrameLog Log { get; } = new();

    /// <summary>Off, frames are drawn a little faster.</summary>
    public bool KeepsLog { get; init; } = true;

    /// <summary>Where the pictures of the films behind the scenes come from. Whoever made it disposes it, after this object. Null for scenes without films.</summary>
    public IBackdropFilms? BackdropFilms { get; init; }

    /// <summary>For a window: the two sizes below are known also for what is so small that nothing is seen of it.</summary>
    public bool KnowsAllSizes { get; init; }

    /// <summary>For tests: whether anything was made for what is behind the scenes.</summary>
    internal bool HasBackdrop => _backdrop is not null;

    /// <summary>For the user, each one once.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>The full paths of the effects that the last picture should have and could not use; <see cref="Warnings"/> say why.</summary>
    public ImmutableArray<string> UnusableEffects => _world.Unusable;

    /// <summary>What the objects of the last picture get by themselves, and what is wrong with their effects. Another object after each change; null for a scene without a project.</summary>
    internal SceneEffects? EffectsByThemselves => _world.ByThemselves;

    /// <summary>For tests.</summary>
    internal FrameMeshes Meshes => _meshes;

    /// <summary>For tests.</summary>
    internal TextureFiles Textures => _textures;

    /// <summary>For tests.</summary>
    internal EffectWorld Effects => _world;

    /// <summary>For tests.</summary>
    internal EffectValues Values { get; }

    /// <summary>For tests: how often the scene was drawn, with what nobody gets to see.</summary>
    internal int Drawings { get; private set; }

    /// <summary>Of the film that the last frame needed, also when only a board shows it. Null for none, or one that cannot be used.</summary>
    public BackdropSize? FilmSize => _backdrop?.FilmSize;

    /// <summary>The same of the still picture behind the scene.</summary>
    public BackdropSize? PictureSize => _backdrop?.PictureSize;

    /// <inheritdoc cref="EffectWorld.ReloadTextures"/>
    public void ReloadTextures()
    {
        _world.ReloadTextures();
        ReloadBackdrops();
    }

    /// <summary>With the next frame the film and the picture behind the scene are read again.</summary>
    public void ReloadBackdrops()
    {
        _backdrop?.Reload();
        _drawnAlike = 0;
        _still.Forget();
    }

    /// <inheritdoc cref="EffectWorld.FollowsFiles"/>
    public bool FollowsFiles
    {
        get => _world.FollowsFiles;
        set => _world.FollowsFiles = value;
    }

    /// <summary>Gets what is wrong with the effects as it is found, on the thread that draws. Other than in <see cref="Warnings"/> a fault comes again when it is found in a file that was read again.</summary>
    public Action<EffectNote>? EffectNoted { get; init; }

    /// <inheritdoc cref="EffectWorld.ReloadAll"/>
    public void UpdateEffects() => _world.ReloadAll();

    /// <summary>For tests: the next frame then knows all files as they are now.</summary>
    internal void LookForChanges() => _watch.Look();

    /// <summary>Draws one frame. The texture belongs to the renderer and is overwritten by the next frame.</summary>
    /// <param name="dumps">Gets the contents of all render targets; this takes a lot of memory.</param>
    public GpuTexture Render(FrameState state, List<TargetDump>? dumps = null) => Render(state, dumps, null, null, null);

    /// <summary>The same with marks over it, as a window shows them, in a picture beside the one that the scene is drawn to.</summary>
    public GpuTexture Render(FrameState state, OverlayState overlay) => Render(state, null, null, null, overlay);

    /// <summary>For tests, which look whether the marks get into what is stored.</summary>
    internal GpuTexture Render(FrameState state, List<TargetDump> dumps, OverlayState overlay) => Render(state, dumps, null, null, overlay);

    /// <summary>Draws one frame for a window. <see cref="WindowOutput.Present"/> then shows it.</summary>
    /// <param name="output">Has the size of the frame.</param>
    /// <param name="overlay">Marks for whoever edits, over everything; null for none.</param>
    public void Render(FrameState state, WindowOutput output, GpuTimer? timer = null, OverlayState? overlay = null) => Render(state, null, output, timer, overlay);

    /// <summary>
    /// Whether to draw this would only give the picture that is there already: nothing of the scene is another than at the last pictures, no effect moves with a clock or with what it has kept from the
    /// picture before, no file has changed, and it was drawn often enough. To be asked before each picture, with what is drawn then; whatever else is drawn in between ends it. Of the <see cref="BackdropFilms"/>
    /// it does not know whether they have given the right picture.
    /// </summary>
    public bool IsStill(FrameState state, OverlayState? overlay = null)
    {
        if (!_still.Take(state, overlay, _wishes) || _world.HasWork)
        {
            _drawnAlike = 0;
        }

        _asked = state;
        return _drawnAlike >= FramesUntilStill && !_wishes.Past;
    }

    /// <summary>
    /// Whether an effect of the last picture goes from what it has kept towards something, as far as the time since the picture before allows: an eye that gets used to the light, for example. Then a
    /// picture hangs on how long the scene has been looked at. That is taken from one effect that asks for ELAPSEDTIME and also shows what was there before; one with SyncInEditMode is none,
    /// as for it no time passes while the project is stopped.
    /// </summary>
    public bool Adapts
    {
        get
        {
            foreach (var instance in _world.Instances)
            {
                if (instance.ElapsedIn == _runtime.Frame && instance.PastIn == _runtime.Frame)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Whether something in the scene shows the picture before, and whether it is seen now.</summary>
    private static (bool Has, bool Shows) FindScreen(FrameState state)
    {
        var (has, shows) = (false, false);
        foreach (var item in state.ScreenCapture == ScreenCapture.Off ? [] : state.Objects)
        {
            has |= item.Model.ShowsScreen;
            shows |= item.Visible && item.Model.ShowsScreen;
        }

        return (has, shows);
    }

    private GpuTexture Render(FrameState state, List<TargetDump>? dumps, WindowOutput? output, GpuTimer? timer, OverlayState? overlay)
    {
        if (state != _asked)
        {
            _drawnAlike = 0;
            _still.Forget();
        }

        _asked = null;
        WarnAboutTextures(state);
        var backdrop = PrepareBackdrop(state);
        var showsLast = state.ScreenCapture is ScreenCapture.Whole or ScreenCapture.Middle;
        while (true)
        {
            try
            {
                _wishes.Clear();
                _world.Sync(state);
                var (hasScreen, showsScreen) = FindScreen(state);
                _textures.Screen = !hasScreen ? null : showsLast ? (_picture ??= new ScreenPicture(_gpu)).Texture : backdrop?.Film ?? _textures.Black;
                var work = _world.Prepare(state);
                FitScreen(state, work.PostEffects.Length > 0);
                Values.Update(state, _world.Instances, _textures, _wishes, _runtime.Frame + 1);

                // In the picture before is the one before that, and so on: a change comes further in with each picture, and nobody knows how far that is seen.
                _wishes.Past |= showsScreen && showsLast;
                if (showsScreen && showsLast && _film != state.Film)
                {
                    // There is no picture before. It takes the one that comes now, so nobody sees a white screen, and what was looked at earlier does not matter.
                    var first = _world.PrepareWithoutTrace(state, work);
                    for (var i = 0; i < FirstDrawings; i++)
                    {
                        Log.Clear();
                        _frame.Render(state, first, null, null, null, null, beginsFilm: i == 0);
                    }
                }

                Log.Clear();
                var result = _frame.Render(state, work, dumps, output, timer, overlay is { Shapes.IsEmpty: true, Bodies.IsEmpty: true } ? null : overlay);
                _film = hasScreen && showsLast ? state.Film : NoFilm;
                _drawnAlike++;
                return result;
            }
            catch (EffectFailure failure)
            {
                if (failure.Instance == _standard)
                {
                    // Without the program's own effect there is nothing left to fall back to.
                    ExceptionDispatchInfo.Throw(failure.InnerException!);
                }

                // Nothing of the frame was executed. Draw it again without this effect.
                _world.Reject(failure.Instance, failure.InnerException!);
                _world.TouchAll();
                _screen?.Colors[0]!.Touch();
                _shadowMap?.Colors[0]!.Touch();
            }
        }
    }

    /// <returns>Null when nothing is behind this scene.</returns>
    private Backdrop? PrepareBackdrop(FrameState state)
    {
        var hasNone = state.Backdrops.IsEmpty && state.CapturedFilm is null;
        if (!hasNone)
        {
            _backdrop ??= new Backdrop(_gpu, BackdropFilms, Warn, KnowsAllSizes);
        }

        // Also when it has nothing to do any more: then it lets go of the film.
        _backdrop?.Prepare(state);
        return hasNone ? null : _backdrop;
    }

    public void Dispose()
    {
        _watch.Dispose();
        _runtime.Dispose();
        _world.Dispose();
        _standard.Program.Dispose();
        _screen?.Dispose();
        _antialiased?.Dispose();
        _shadowMap?.Dispose();
        _picture?.Dispose();
        _backdrop?.Dispose();
        _overlays?.Dispose();
        Values.Dispose();
        _textures.Dispose();
        _meshes.Dispose();
    }

    /// <summary>
    /// Full paths of the files this scene is drawn from: models, their textures, effects, and what those include and load.
    /// Nothing is drawn.
    /// </summary>
    public IEnumerable<string> FilesOf(FrameState state)
    {
        _world.Sync(state);
        return state.Objects.SelectMany(item => item.Model.TexturePaths.OfType<string>().Append(item.File).Concat(item.Effects.Select(effect => effect.File).OfType<string>()))
            .Concat(state.Backdrops.Append(state.CapturedFilm).OfType<BackdropState>().Select(backdrop => backdrop.File)).Concat(_world.Files);
    }

    /// <summary>
    /// With self shadow only the shadow colour of a toon is used. That was recorded for the shared toons 01 to 06, so there 04 is
    /// as good as the others. Of 07 to 10 nothing was recorded.
    /// </summary>
    private void WarnAboutTextures(FrameState state)
    {
        foreach (var item in state.Objects)
        {
            if (!item.Visible)
            {
                continue;
            }

            if (state.ScreenCapture == ScreenCapture.Off && item.Model.ShowsScreen)
            {
                Warn($"{Path.GetFileName(item.File)}: screen.bmp は、画面そのものを映すための名前です。この場面では画面の取り込みが切なので、MMDと同じように、アクセサリの影がオンなら黒く、オフならテクスチャなしで描きます。");
            }

            var (hasUnchecked, hasUnknown) = (false, false);
            foreach (var material in item.Model.Materials)
            {
                hasUnchecked |= material.SharedToon && material.ToonIndex == TextureFiles.UncheckedToon;
                hasUnknown |= material.SharedToon && material.ToonIndex >= TextureFiles.FirstUnknownToon;
            }

            if (hasUnchecked && state.ShadowMode == ShadowMode.Off && _saidToons.Add((item.File, false)))
            {
                Warn($"{Path.GetFileName(item.File)}: 共有トゥーン04の、明るい色から影の色へ変わる位置は、MMDの画像とまだ比べていません。本物と違うことがあります。");
            }

            if (hasUnknown && _saidToons.Add((item.File, true)))
            {
                Warn($"{Path.GetFileName(item.File)}: 共有トゥーン07から10までの色は、MMDの画像とまだ比べていません。本物と違うことがあります。");
            }
        }
    }

    /// <summary>
    /// Post effects draw with MULTISAMPLEANTIALIAS off (recorded). Direct3D 12 has no such state for a target with
    /// several samples, so they get a screen without; the objects are still drawn with antialiasing, see DrawContents.
    /// </summary>
    private void FitScreen(FrameState state, bool hasPostEffects)
    {
        var samples = state.Antialias && !hasPostEffects ? EffectTarget.Samples : 1;
        _screen = Fit(_screen, state.Width, state.Height, D3D9Format.A8R8G8B8, samples);
    }

    private RenderTargets FindAntialiased(GpuTexture like) => _antialiased = Fit(_antialiased, like.Width, like.Height, like.Format, EffectTarget.Samples);

    /// <summary>The same targets if they fit, otherwise new ones.</summary>
    private RenderTargets Fit(RenderTargets? known, int width, int height, D3D9Format format, int samples)
    {
        var depth = _world.DepthSize(width, height, samples);
        if (known?.Colors[0]!.Target is { } target && (target.Width, target.Height, target.Format, target.Samples) == (width, height, format, samples)
            && (known.Depth!.Width, known.Depth.Height) == depth)
        {
            return known;
        }

        var result = RenderTargets.Create(_gpu, width, height, format, samples: samples, depthSize: depth);
        known?.Dispose();
        _runtime.ForgetTargets();
        return result;
    }

    private EffectProgram ReadProgram(string file, bool hasMipmaps) => new(file, _cache, Warn, _compiler, _gpu.Pipelines, _cancel, Note, hasMipmaps);

    private void Note(EffectNote note) => EffectNoted?.Invoke(note);

    private void Warn(string text)
    {
        if (!_warnings.Contains(text))
        {
            _warnings.Add(text);
        }
    }

    /// <summary>One frame while it is recorded: the order of things. The same object for all frames, which then need no new memory.</summary>
    private sealed class Frame
    {
        private readonly FrameRenderer _renderer;
        private readonly FxRuntime _runtime;
        private readonly Action<CommandContext> _record;

        /// <summary>What each post effect calls when it wants the others to draw.</summary>
        private readonly List<Action<ScreenContents>> _others = [];

        /// <summary>Those that nothing uses at the moment.</summary>
        private readonly Stack<DrawState> _draws = [];
        private FrameState _state = null!;
        private FrameWork _work = null!;
        private CommandContext _context = null!;
        private RenderTargets _screen = null!;
        private bool _hasDumps;
        private bool _beginsFilm;
        private TargetCopies? _copies;

        /// <summary>What is behind this scene; null for nothing.</summary>
        private Backdrop? _backdrop;
        private WindowOutput? _output;
        private GpuTimer? _timer;
        private OverlayState? _overlay;
        private GpuTexture? _result;

        public Frame(FrameRenderer renderer)
        {
            (_renderer, _runtime) = (renderer, renderer._runtime);
            _record = Record;
        }

        /// <summary>Records and sends the frame.</summary>
        /// <param name="beginsFilm">What the stage's screen shows is of another film: it begins white.</param>
        public GpuTexture Render(FrameState state, FrameWork work, List<TargetDump>? dumps, WindowOutput? output, GpuTimer? timer, OverlayState? overlay, bool beginsFilm = false)
        {
            _beginsFilm = beginsFilm;
            (_state, _work, _hasDumps, _output, _timer, _overlay) = (state, work, dumps is not null, output, timer, overlay);
            try
            {
                try
                {
                    _renderer._gpu.Submit(_record);
                }
                catch
                {
                    _renderer._meshes.NotSent();
                    _renderer._backdrop?.NotSent();
                    throw;
                }

                timer?.Sent();
                dumps?.AddRange(_copies!.Read());
                return _result!;
            }
            finally
            {
                _copies?.Dispose();
                _copies = null;

                // The scene may be gone before the next frame.
                (_state, _work, _context, _output, _timer, _overlay) = (null!, null!, null!, null, null, null);
            }
        }

        private void Record(CommandContext context)
        {
            _renderer.Drawings++;
            _timer?.Start(context);
            _context = context;
            _screen = _renderer._screen!;
            _copies = _hasDumps ? new TargetCopies(_renderer._gpu, context, _renderer.Log) : null;
            _runtime.Begin(
                context, _renderer.KeepsLog || _hasDumps ? _renderer.Log : null, _state.ShadowMode == ShadowMode.Off ? null : _renderer.ShadowMapFor(_state).Colors[0], _copies, _screen,
                _renderer._world.DepthSize(_state.Width, _state.Height, 1));
            _renderer._meshes.Update(context, _state, _work);
            _backdrop = _state.Backdrops.IsEmpty && _state.CapturedFilm is null ? null : _renderer._backdrop;
            _backdrop?.Send(context);
            if (_beginsFilm)
            {
                context.ClearTexture(_renderer._textures.Screen!, Vector4.One);
            }

            _result = Draw();
            if (_renderer._textures.Screen is not null && _state.ScreenCapture != ScreenCapture.Film)
            {
                _renderer._picture!.Take(context, _screen.Colors[0]!.Target, _state.ScreenCapture);
            }

            _output?.Take(context, _result);
            if (_overlay is { } overlay)
            {
                // On a copy, now that all has been taken that looks at the picture later.
                _result = (_renderer._overlays ??= new Overlay(_renderer._gpu)).Draw(context, _result, _output?.Next, overlay, _state.Camera);
                _output?.Finish(context);
            }

            _timer?.Stop(context);
        }

        private GpuTexture Draw()
        {
            _runtime.ClearBeside(_screen);
            if (_state.ShadowMode != ShadowMode.Off)
            {
                var targets = _renderer.ShadowMapFor(_state);
                _runtime.Clear(targets, ClearParts.Target | ClearParts.Depth, Vector4.One);
                Draw(_work.ShadowMap, targets, -1);
            }

            foreach (var offscreen in _work.Offscreens)
            {
                var targets = offscreen.Target.Offscreen!;
                _runtime.Clear(targets, ClearParts.All, offscreen.ClearColor, offscreen.ClearDepth);
                Draw(offscreen.Items, targets, offscreen.Owner);
            }

            DrawPostEffects(_work.PostEffects.Length - 1, new ScreenContents(_screen, new Vector4(_state.Background, 0), 1));
            _copies?.LeaveAll();
            return _screen.Colors[0]!.Read(_context, false);
        }

        /// <summary>The effect loaded last is the outermost; what it asks for with ScriptExternal are the others and in the end the objects.</summary>
        private void DrawPostEffects(int index, ScreenContents outer)
        {
            if (index < 0)
            {
                DrawContents(outer);
                return;
            }

            var effect = _work.PostEffects[index];
            if (!effect.Technique.CallsOthers)
            {
                // Nobody would draw the scene otherwise.
                DrawPostEffects(index - 1, outer);
            }

            while (_others.Count <= index)
            {
                var next = _others.Count - 1;
                _others.Add(inner => DrawPostEffects(next, inner));
            }

            Run(effect, outer.Targets, -1, _others[index]);
        }

        private void DrawContents(ScreenContents outer)
        {
            var background = new Vector4(_state.Background, 0);
            if (!_state.Antialias || outer.Targets.Colors[0]!.Target.Samples > 1)
            {
                DrawContents(outer.Targets, background, 1);
                return;
            }

            // As recorded: MME lets the objects be drawn with antialiasing although the target of the effect has none. The
            // background of MMD does not get in there, it is cleared on the screen.
            var targets = _renderer.FindAntialiased(outer.Targets.Colors[0]!.Target);
            _runtime.ClearBeside(targets);
            var isScreen = outer.Targets.Colors[0] == _screen.Colors[0];
            DrawContents(targets, isScreen ? background : outer.ClearColor, isScreen ? 1 : outer.ClearDepth);
            _runtime.Resolve(targets, outer.Targets);
            _runtime.Clear(_screen, isScreen ? ClearParts.Depth | ClearParts.Stencil : ClearParts.All, background);
        }

        private void DrawContents(RenderTargets targets, Vector4 color, float depth)
        {
            _runtime.Clear(targets, ClearParts.All, color, depth);
            if (_backdrop is not null)
            {
                _runtime.DrawBackdrop(targets, _backdrop);
            }

            if (_state.HasAxes)
            {
                _runtime.DrawAxes(targets, _state.Camera.View * _state.Camera.Projection);
            }

            Draw(_work.PreEffects, targets, -1);
            Draw(_work.Items, targets, -1);
        }

        /// <summary>
        /// MMD draws the outlines of all models after the last body and leaves the blending as that had it: in look_additive those of the other model are added as well. There the model
        /// that is added is the last one; that otherwise nothing is added is concluded, not seen.
        /// </summary>
        private bool AddsOutlines()
        {
            for (var i = _state.Objects.Length - 1; i >= 0; i--)
            {
                if (_state.Objects[i] is { Visible: true, Model.IsAccessory: false } last)
                {
                    return last.IsAdditive;
                }
            }

            return false;
        }

        private void Draw(DrawItem[] items, RenderTargets targets, int owner)
        {
            foreach (var item in items)
            {
                if (!IsHidden(item))
                {
                    Run(item, targets, owner, null);
                }
            }
        }

        /// <summary>
        /// Whether it is a model of which only the shadows are to be seen, or an outline while only the edges of the triangles are drawn: these have none, as recorded (wire_on). What an effect draws on the whole
        /// screen is no part of the model that carries it.
        /// </summary>
        private bool IsHidden(DrawItem item) => (_state.IsWireframe && item.Pass == MmdPass.Edge && !item.Effect.Program.IsScene) || _state.ModelOpacity <= 0 && item.Pass is MmdPass.Object or MmdPass.ObjectSs or MmdPass.Edge && !_state.Objects[item.Object].Model.IsAccessory
            && item.Effect.Program is { IsScene: false, Order: EffectOrder.Standard };

        private void Run(DrawItem item, RenderTargets targets, int owner, Action<ScreenContents>? external)
        {
            // Post effects see the size of the screen even when another one makes them draw to a texture.
            var size = external is null && owner >= 0 || item.Pass == MmdPass.ZPlot ? targets.Size : new Vector2(_state.Width, _state.Height);
            var draw = _draws.TryPop(out var known) ? known : new DrawState();
            draw.Set(_state, item.Object, item.Material, item.Pass, owner, size, _renderer._textures);
            draw.Wishes = _renderer._wishes;
            var start = item.Effect.Program.IsScene || external is not null
                ? FxRuntime.ScreenStartStates
                : FxRuntime.StartStates(
                    item.Pass, draw.ModelMaterial.Flags, _state.Antialias, _state.ShadowMode != ShadowMode.Off, !draw.State.Model.IsAccessory && draw.MaterialState.Diffuse.W < 1,
                    item.Pass == MmdPass.Edge ? AddsOutlines() : draw.State.IsAdditive, _state.IsWireframe);
            _runtime.Run(item, draw, targets, start, external);
            draw.Clear();
            _draws.Push(draw);
        }
    }

    private RenderTargets ShadowMapFor(FrameState state)
    {
        _lacksFineShadows &= state.HasFineShadows;
        var size = state.HasFineShadows && !_lacksFineShadows ? FineShadowMapSize : ShadowMapSize;
        if (_shadowMap is { } known && known.Size.X != size)
        {
            _shadowMap = null;
            known.Dispose();
            _runtime.ForgetTargets();
        }

        try
        {
            return _shadowMap ??= RenderTargets.Create(_gpu, size, size, D3D9Format.R32F, depth: D3D9Format.D24X8);
        }
        catch (GpuException error) when (error.Problem == GpuProblem.OutOfMemory && size == FineShadowMapSize)
        {
            // MMD's readme warns that it can crash here. The switch is remembered, so this would come back with every project.
            _lacksFineShadows = true;
            Warn("グラフィックボードのメモリーが足りないため、「美影」を使えません。セルフ影は、ふつうの細かさで描きます。");
            return ShadowMapFor(state);
        }
    }
}
