using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>One technique to be run: for a material, or once for an effect that draws the screen.</summary>
/// <param name="Standard">What the standard drawing does for the same; only for a technique that <see cref="PreparedTechnique.NeedsStandard"/>.</param>
internal sealed record DrawItem(int Object, int Material, MmdPass Pass, EffectInstance Effect, PreparedTechnique Technique, PreparedTechnique? Standard = null);

/// <param name="Owner">Index of the object whose effect declares it.</param>
internal sealed record OffscreenWork(int Owner, EffectTarget Target, Vector4 ClearColor, float ClearDepth, DrawItem[] Items);

/// <summary>Everything a frame has to draw. All shaders are compiled.</summary>
/// <param name="ShadowMap">Depth from the light for MMD's self shadow.</param>
/// <param name="Offscreens">In the order they are drawn.</param>
/// <param name="PostEffects">In the order they were loaded; the last one starts first.</param>
internal sealed record FrameWork(DrawItem[] ShadowMap, OffscreenWork[] Offscreens, DrawItem[] PreEffects, DrawItem[] PostEffects, DrawItem[] Items);

/// <summary>
/// The effects of a scene: which object uses which one where, and their textures. When objects come or go, the size of the screen or an effect file
/// changes, only what that touches is made anew. All the rest stays, with what effects have drawn into their textures over many frames.
/// </summary>
/// <remarks>
/// An effect that adds up earlier frames shows what it has seen, so its picture also depends on the frames before. That is no contradiction to "the same
/// project and the same frame give the same picture": what gets into the textures comes from the frames alone, never from a clock, so the same frames
/// one after the other, from a new renderer on, always give the same pictures. Whoever needs one frame by itself starts with a new renderer and draws it
/// <see cref="FrameRenderer.FramesUntilStill"/> times. In a window, where the user jumps, resizes and saves effects, the history is that of the window.
/// </remarks>
internal sealed class EffectWorld : IDisposable
{
    private readonly EffectInstance _standard;

    /// <summary>Effect files that could not be used for a reason that will pass; the next update tells the <see cref="FileWatch"/>.</summary>
    private readonly HashSet<string> _again = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, bool, EffectProgram> _read;
    private readonly TextureFiles _textures;
    private readonly FileWatch _watch;
    private readonly Action<string> _warn;
    private readonly Action<EffectNote> _note;
    private readonly EffectTargets _targets;

    /// <summary>All effect files in use, by their full path, also those that cannot be read.</summary>
    private readonly Dictionary<string, Loaded> _programs = new(StringComparer.OrdinalIgnoreCase);

    private Entry[] _entries = [];

    /// <summary>All effects of all objects that can be used, in the order they are asked for. Who comes first decides about shared textures.</summary>
    private readonly List<EffectInstance> _instances = [];

    /// <summary>Those of the effects on the main screen.</summary>
    private readonly List<Offscreen> _offscreens = [];

    /// <summary>Those of effects that run only within another one, as the lights of ray-mmd with their shadows: after the one they run in. The window has no tab for them.</summary>
    private readonly List<Offscreen> _nested = [];
    private (int Width, int Height) _screen;

    /// <summary>See <see cref="FrameState.UsesEffects"/>.</summary>
    private bool _usesEffects = true;

    /// <summary>See <see cref="FrameState.HasMipmaps"/>.</summary>
    private bool _hasMipmaps = true;

    /// <summary>Whether everything here is as <see cref="_entries"/> and <see cref="_screen"/> say. Not so after an error either; then it is tried again.</summary>
    private bool _isCurrent;
    private (ShadowMode Shadow, bool GroundShadow, bool HasScreen, (bool Visible, bool HasSelfShadow, bool HasGroundShadow)[] Objects, FrameWork Work)? _work;

    /// <summary>While <see cref="PrepareWithoutTrace"/> collects what is drawn in the standard way.</summary>
    private bool _isPlain;

    /// <param name="read">Reads an effect file, with <see cref="FrameState.HasMipmaps"/> or without.</param>
    /// <param name="forget">Called when textures were released that effects drew to.</param>
    public EffectWorld(Gpu gpu, EffectInstance standard, Func<string, bool, EffectProgram> read, TextureFiles textures, FileWatch watch, Action<string> warn, Action<EffectNote> note, Action forget)
    {
        (_standard, _read, _textures, _watch, _warn, _note) = (standard, read, textures, watch, warn, note);
        _targets = new EffectTargets(gpu, forget);
    }

    /// <param name="Tab">What the .emm calls it, see <see cref="EffectTab"/>. A shared texture has one, whoever declares it.</param>
    private sealed record Offscreen(EffectInstance Owner, FxParam Parameter, string Tab)
    {
        public string DefaultEffect => Parameter.Annotations.Find("DefaultEffect") as string ?? "";

        /// <summary>Of the effect; paths start there.</summary>
        public string Folder => Path.GetDirectoryName(Owner.Program.File)!;
    }

    /// <summary>See <see cref="FrameState.EffectTabs"/>.</summary>
    private ImmutableArray<EffectTab>? _tabs;

    /// <param name="Files">Those that decide whether it can be read, and how.</param>
    /// <param name="Newer">Why the files as they are now cannot be used, for the user: the program is from before. Null when it is theirs.</param>
    private sealed record Loaded(EffectProgram? Program, Exception? Error, string[] Files, string? Newer = null);

    /// <summary>One object of the scene with the effects it uses.</summary>
    private sealed class Entry(ObjectState state)
    {
        public ObjectState State { get; private set; } = state;

        /// <summary>As they were when the effects were looked for; the object itself can be changed later.</summary>
        public EffectAssignment[] Effects { get; private set; } = [.. state.Effects];

        public string File { get; private set; } = state.File;

        private (string Id, OwnEffects? Own, string? Default, string? SameName) _more = MoreOf(state);

        private static (string, OwnEffects?, string?, string?) MoreOf(ObjectState state) => (state.EffectId, state.OwnEffects, state.DefaultEffect, state.SameNameEffect);

        /// <summary>Why effects cannot be used, by their full path, for the user.</summary>
        public Dictionary<string, string> Problems { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>By the full path of the effect. Null for one that cannot be used: the standard drawing takes its place.</summary>
        public Dictionary<string, EffectInstance?> Instances { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The effects that something still asks for.</summary>
        public HashSet<string> Used { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// What it gets where nothing is assigned to it: for each offscreen target, and for the main screen under the entry itself. The disk is asked for that, and it is the same for
        /// all materials and passes, so it is kept while the objects are gone through once, see <see cref="ForgetDefaults"/>.
        /// </summary>
        public Dictionary<object, EffectAssigner.Choice> Defaults { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>One that is in use stays even if its file is gone: some programs delete a file before they write it anew.</summary>
        public Func<string, bool> IsInUse => field ??= file => Instances.GetValueOrDefault(file) is not null;

        public void Set(ObjectState state) => (State, File, Effects, _more) = (state, state.File, [.. state.Effects], MoreOf(state));

        public bool Fits(ObjectState state)
        {
            if (State.Pose != state.Pose || File != state.File || _more != MoreOf(state) || Effects.Length != state.Effects.Length)
            {
                return false;
            }

            for (var i = 0; i < Effects.Length; i++)
            {
                if (!IsSame(Effects[i], state.Effects[i]))
                {
                    return false;
                }
            }

            return true;
        }

        // Who builds the state anew for each frame has new lists with the same numbers.
        private static bool IsSame(EffectAssignment a, EffectAssignment b) =>
            a == b || (a.Tab == b.Tab && a.File == b.File && a.IsHidden == b.IsHidden && a.IsHiddenByDefault == b.IsHiddenByDefault && a.IsAutomatic == b.IsAutomatic
                && a.Materials is not null && b.Materials is not null && a.Materials.SequenceEqual(b.Materials));
    }

    /// <summary>
    /// 自動更新: what has changed on the disk comes into the picture. Off, all stays as it was read, until this is on again or <see cref="ReloadAll"/> is called. What is needed for the first time is
    /// read as it is then.
    /// </summary>
    public bool FollowsFiles { get; set; } = true;

    /// <summary>All files the effects come from, with what they include and load.</summary>
    public IEnumerable<string> Files => _programs.Values.SelectMany(loaded => loaded.Files.Concat(TexturesOf(loaded)));

    /// <summary>The full paths of the effects that something should be drawn with and cannot, as of the last <see cref="Sync"/>. The standard drawing takes their place.</summary>
    public ImmutableArray<string> Unusable { get; private set; } = [];

    /// <summary>What the objects get by themselves, as of the last <see cref="Sync"/>; null for a scene, which has no .emm.</summary>
    public SceneEffects? ByThemselves { get; private set; }

    private static IEnumerable<string> TexturesOf(Loaded loaded) =>
        loaded.Program is not { } program ? [] : program.Fx.Params.Select(parameter => EffectInstance.FileOf(program, parameter)?.File).OfType<string>();

    /// <summary>
    /// To be called before each frame: brings everything up to date with the objects, their effects, the size of the screen and the files. Costs nothing
    /// when nothing has changed.
    /// </summary>
    /// <exception cref="GpuException">Something else than an effect is in the way, such as too little memory.</exception>
    public void Sync(FrameState state)
    {
        var since = DateTime.UtcNow;
        if (FollowsFiles && _watch.HasChanges)
        {
            Reload(_watch.Take());
        }

        if (_hasMipmaps != state.HasMipmaps)
        {
            // Another text for the compiler. What cannot be used that way is not drawn as it was before: a film, which knows nothing of that, shall show the same as the window.
            _hasMipmaps = state.HasMipmaps;
            Reload(_programs.Values.SelectMany(loaded => loaded.Files).ToHashSet(StringComparer.OrdinalIgnoreCase), keepsOld: false);
        }

        if (!FitsObjects(state))
        {
            TakeObjects(state.Objects);
            _isCurrent = false;
        }

        if (!(_tabs is { } known ? state.EffectTabs is { } tabs && (known == tabs || known.SequenceEqual(tabs)) : state.EffectTabs is null))
        {
            (_tabs, _isCurrent) = (state.EffectTabs, false);
        }

        if (_usesEffects != state.UsesEffects)
        {
            (_usesEffects, _isCurrent) = (state.UsesEffects, false);
        }

        if (_screen != (state.Width, state.Height))
        {
            _screen = (state.Width, state.Height);
            _isCurrent = false;
        }

        if (!_isCurrent)
        {
            Update(since);
        }
    }

    /// <summary>
    /// Finds the techniques for what this frame shows and compiles them. <see cref="Sync"/> comes first.
    /// </summary>
    public FrameWork Prepare(FrameState state)
    {
        while (_work is not { } known || !IsFor(known, state))
        {
            try
            {
                _work = (state.ShadowMode, state.GroundShadow, _textures.Screen is not null, [.. state.Objects.Select(item => (item.Visible, item.HasSelfShadow, item.HasGroundShadow))], Collect(state));
            }
            catch (EffectFailure failure) when (failure.Instance != _standard)
            {
                Reject(failure.Instance, failure.InnerException!);
                Sync(state);
            }
        }

        return _work.Value.Work;

        bool IsFor((ShadowMode Shadow, bool GroundShadow, bool HasScreen, (bool Visible, bool HasSelfShadow, bool HasGroundShadow)[] Objects, FrameWork Work) known, FrameState state)
        {
            var isSame = known.Shadow == state.ShadowMode && known.GroundShadow == state.GroundShadow && known.HasScreen == _textures.Screen is not null;
            for (var i = 0; i < state.Objects.Length; i++)
            {
                isSame &= known.Objects[i] == (state.Objects[i].Visible, state.Objects[i].HasSelfShadow, state.Objects[i].HasGroundShadow);
            }

            return isSame;
        }
    }

    /// <summary>
    /// The same scene to be drawn before the picture that counts, without a trace in the effects. When none of them has textures to draw to, nothing can stay behind and it is all
    /// the same. Otherwise everything is drawn in the standard way, and what only carries an effect for the screen is left out.
    /// </summary>
    /// <param name="work">What <see cref="Prepare"/> gave for this frame.</param>
    public FrameWork PrepareWithoutTrace(FrameState state, FrameWork work)
    {
        if (!_instances.Exists(instance => Array.Exists(instance.Program.Fx.Params, EffectTarget.IsTarget)))
        {
            return work;
        }

        _isPlain = true;
        try
        {
            return Collect(state);
        }
        finally
        {
            _isPlain = false;
        }
    }

    /// <summary>
    /// From now on the object is drawn in the standard way instead, until the files of the effect change. When the effect itself cannot be compiled,
    /// whatever the reason, that is so for all objects that have it, also for those that come later. <see cref="Sync"/> has to be called again.
    /// </summary>
    public void Reject(EffectInstance instance, Exception error)
    {
        (_isCurrent, _work) = (false, null);
        var program = instance.Program;
        var isAboutAll = error is FxException;
        if (isAboutAll && _programs.FirstOrDefault(entry => entry.Value.Program == program) is { Key: { } key, Value: var loaded })
        {
            _programs[key] = loaded with { Error = error, Newer = null };
            NoteIfItPasses(key, error);
        }

        foreach (var entry in _entries)
        {
            foreach (var (file, other) in entry.Instances)
            {
                if (other == instance || (isAboutAll && other?.Program == program))
                {
                    entry.Instances[file] = null;
                    WarnAbout(entry, file, error, program.Order == EffectOrder.Standard);
                }
            }
        }
    }

    /// <summary>All pictures are read again, those of models and those of effects.</summary>
    public void ReloadTextures()
    {
        _textures.ForgetAll();
        (_isCurrent, _work) = (false, null);
    }

    /// <summary>
    /// All effects are read again, whether somebody has seen a change or not, and with them all pictures. One that cannot be used now goes on as it was, as after every change: see
    /// <see cref="Reload"/>. What effects have drawn into their textures over many frames stays.
    /// </summary>
    public void ReloadAll()
    {
        // These come with all the others.
        _watch.Take();
        Reload(_programs.Values.SelectMany(loaded => loaded.Files).ToHashSet(StringComparer.OrdinalIgnoreCase));
        ReloadTextures();
    }

    /// <summary>Whether the next <see cref="Sync"/> has something to do that does not come from the scene.</summary>
    public bool HasWork => !_isCurrent || (FollowsFiles && _watch.HasChanges);

    /// <summary>All effects of all objects that can be used.</summary>
    public IReadOnlyList<EffectInstance> Instances => _instances;

    public void TouchAll() => _targets.TouchAll();

    /// <inheritdoc cref="EffectTargets.DepthSize"/>
    public (int Width, int Height) DepthSize(int width, int height, int samples) => _targets.DepthSize(width, height, samples);

    public void Dispose()
    {
        _targets.Dispose();
        foreach (var loaded in _programs.Values)
        {
            loaded.Program?.Dispose();
        }

        _programs.Clear();
    }

    private bool FitsObjects(FrameState state)
    {
        if (_entries.Length != state.Objects.Length)
        {
            return false;
        }

        for (var i = 0; i < _entries.Length; i++)
        {
            if (!_entries[i].Fits(state.Objects[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// An object that was there before keeps its effects, wherever it stands now. It is known by its <see cref="ObjectState.Pose"/>; for one that has a new one,
    /// as when a scene is read again, the same model and file count.
    /// </summary>
    /// <remarks>
    /// So an object that takes the place of an equal one from one frame to the next goes on with what the effects of that one have drawn; with a frame in between it starts
    /// anew. When several equal ones get a new <see cref="ObjectState.Pose"/> at the same time, they are matched in their order. Whoever wants neither keeps the
    /// <see cref="ObjectState.Pose"/> of an object as long as it is the same.
    /// </remarks>
    private void TakeObjects(ObjectState[] objects)
    {
        var free = _entries.ToList();
        var entries = new Entry[objects.Length];
        Match((entry, item) => entry.State.Pose == item.Pose);
        Match((entry, item) => entry.State.Model == item.Model && entry.File == item.File);
        for (var i = 0; i < objects.Length; i++)
        {
            entries[i] ??= new Entry(objects[i]);
            entries[i].Set(objects[i]);
            foreach (var instance in entries[i].Instances.Values.OfType<EffectInstance>())
            {
                instance.Owner = i;
            }
        }

        _entries = entries;

        void Match(Func<Entry, ObjectState, bool> isSame)
        {
            for (var i = 0; i < objects.Length; i++)
            {
                if (entries[i] is null && free.Find(entry => isSame(entry, objects[i])) is { } found)
                {
                    entries[i] = found;
                    free.Remove(found);
                }
            }
        }
    }

    /// <summary>Finds the effects of all objects and gives them their textures. What is there already and still wanted stays.</summary>
    /// <param name="since">No file was read before.</param>
    private void Update(DateTime since)
    {
        _work = null;
        while (true)
        {
            FindEffects();
            foreach (var instance in _instances)
            {
                instance.ForgetFiles();
            }

            SharedFiles.Connect(_instances);
            if (_targets.Fit(_instances, _screen.Width, _screen.Height) is not var (failed, error))
            {
                break;
            }

            Reject(failed, error);
        }

        foreach (var entry in _entries)
        {
            foreach (var file in entry.Instances.Keys.Where(file => !entry.Used.Contains(file)).ToArray())
            {
                entry.Instances.Remove(file);
                entry.Problems.Remove(file);
            }
        }

        foreach (var (file, loaded) in _programs.Where(item => !Array.Exists(_entries, entry => entry.Used.Contains(item.Key))).ToArray())
        {
            _programs.Remove(file);
            loaded.Program?.Dispose();
        }

        _textures.KeepOnly(_entries.Select(entry => entry.State.Model), _programs.Values.SelectMany(TexturesOf));

        // Also what is not there: an effect with the name of the model, or a missing picture, may be put there later.
        _watch.Set(
            [
                .. _programs.Values.SelectMany(loaded => loaded.Files), .. _entries.SelectMany(entry => entry.Used),
                .. _entries.Select(entry => EffectAssigner.SameNameFile(entry.State)).OfType<string>(), .. _textures.Bad,
            ],
            since, _textures.OfEffects);
        foreach (var file in _again)
        {
            _watch.TryAgain(file);
        }

        _again.Clear();
        var byThemselves = _tabs is null ? null : FindByThemselves();

        // Who shows them need not begin anew when only the size of the screen is another.
        if (byThemselves is null || ByThemselves?.IsSame(byThemselves) != true)
        {
            ByThemselves = byThemselves;
        }

        Unusable = [.. _entries.SelectMany(entry => entry.Instances.Where(item => item.Value is null).Select(item => item.Key)).Distinct(StringComparer.OrdinalIgnoreCase)];
        _isCurrent = true;
    }

    private void FindEffects()
    {
        _instances.Clear();
        _offscreens.Clear();
        _nested.Clear();
        ForgetDefaults();
        foreach (var entry in _entries)
        {
            entry.Used.Clear();
        }

        for (var i = 0; i < _entries.Length; i++)
        {
            foreach (var effect in EffectsOf(i, null).Distinct())
            {
                _offscreens.AddRange(effect.Program.Fx.Params.Where(parameter => EffectProgram.Is(parameter, "OFFSCREENRENDERTARGET")).Select(parameter => new Offscreen(effect, parameter, parameter.Name)));
            }
        }

        NameTabs();

        // Loads the effects of all tabs, so that a shared texture is known whoever declares it. They can have such targets themselves.
        foreach (var offscreen in _offscreens)
        {
            FindNested(offscreen);
        }

        for (var i = 0; i < _nested.Count; i++)
        {
            FindNested(_nested[i]);
        }
    }

    /// <summary>
    /// Finds the targets of the effects that run in this one. An object has an effect only once, whatever it is used for: one that also runs on the main screen, or in two targets, has one
    /// target and not one for each as in MME.
    /// </summary>
    private void FindNested(Offscreen outer)
    {
        for (var i = 0; i < _entries.Length; i++)
        {
            foreach (var effect in EffectsOf(i, outer).Distinct())
            {
                foreach (var parameter in effect.Program.Fx.Params)
                {
                    // A shared one without annotations is only a reference to somebody else's.
                    if (EffectProgram.Is(parameter, "OFFSCREENRENDERTARGET") && (!parameter.Shared || parameter.Annotations.Length > 0)
                        && !_offscreens.Concat(_nested).Any(other => other.Owner == effect && other.Parameter == parameter))
                    {
                        // Without a tab of its own only what the effect says of it counts, not what is said of one with its name on the main screen.
                        var tab = _tabs is { } tabs ? EffectTab.Find(tabs, parameter.Name, $"{_entries[i].State.EffectId}@{outer.Tab}", isShared: false, _ => true)?.Name : null;
                        _nested.Add(new Offscreen(effect, parameter, tab ?? ""));
                    }
                }
            }
        }
    }

    /// <summary>Finds the tab of each target. Two of one name are different ones, unless they are the same shared texture.</summary>
    private void NameTabs()
    {
        if (_tabs is not { } tabs)
        {
            return;
        }

        var ids = _entries.Select(entry => entry.State.EffectId).ToHashSet();
        var free = tabs.ToList();
        var taken = tabs.Select(tab => tab.Name).Append(EffectAssigner.MainTab).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Those that an .emm speaks of first, so that a name without a tab does not take theirs.
        foreach (var isNew in new[] { false, true })
        {
            for (var i = 0; i < _offscreens.Count; i++)
            {
                var offscreen = _offscreens[i];
                if (FirstOf(offscreen) != offscreen || (isNew && offscreen.Tab.Length > 0))
                {
                    continue;
                }

                var name = offscreen.Parameter.Name;
                if (isNew)
                {
                    name = EffectTab.NewName(name, taken.Contains);
                    taken.Add(name);
                }
                else if (EffectTab.Find(free, name, _entries[offscreen.Owner.Owner].State.EffectId, offscreen.Parameter.Shared, ids.Contains) is { } tab)
                {
                    name = tab.Name;
                    free.Remove(tab);
                }
                else
                {
                    name = "";
                }

                _offscreens[i] = offscreen with { Tab = name };
            }
        }

        for (var i = 0; i < _offscreens.Count; i++)
        {
            _offscreens[i] = _offscreens[i] with { Tab = FirstOf(_offscreens[i]).Tab };
        }
    }

    /// <summary>Of those who declare the same shared texture the first that says something of it; without any annotation it is only a reference to somebody else's.</summary>
    private Offscreen FirstOf(Offscreen offscreen) => !offscreen.Parameter.Shared ? offscreen
        : _offscreens.Find(other => IsSame(other, offscreen) && other.Parameter.Annotations.Length > 0) ?? _offscreens.Find(other => IsSame(other, offscreen))!;

    private static bool IsSame(Offscreen a, Offscreen b) => b.Parameter.Shared && a.Parameter.Shared && a.Parameter.Name == b.Parameter.Name;

    private SceneEffects FindByThemselves()
    {
        var targets = _offscreens.FindAll(offscreen => FirstOf(offscreen) == offscreen);
        var problems = ImmutableDictionary.CreateBuilder<(string, string), string>();
        var older = ImmutableDictionary.CreateBuilder<(string, string), string>();
        foreach (var entry in _entries)
        {
            foreach (var file in entry.Instances.Where(item => item.Value is not null).Select(item => item.Key))
            {
                if (_programs.GetValueOrDefault(file)?.Newer is { } reason)
                {
                    older[(entry.State.EffectId, file.ToUpperInvariant())] = reason;
                }
            }

            foreach (var (file, problem) in entry.Problems)
            {
                problems[(entry.State.EffectId, file.ToUpperInvariant())] = problem;
            }
        }

        var effects = new SceneEffects(
            [.. targets.Select(target => new OffscreenTab(target.Tab, target.Parameter.Annotations.Find("Description") as string ?? "", _entries[target.Owner.Owner].State.EffectId)
            {
                DefaultEffect = EffectAssigner.Shown(target.DefaultEffect, target.Folder),
            })],
            [
                new EmmTab(EmmTab.MainName, "", null, [.. _entries.SelectMany((entry, i) => OfMain(i))]),
                .. targets.Select(target => new EmmTab(target.Tab, _entries[target.Owner.Owner].State.EffectId, null, [.. _entries.SelectMany((entry, i) => OfTarget(i, target))])),
            ],
            ImmutableDictionary<(string, string), string>.Empty);
        return effects with { Problems = problems.ToImmutable(), Older = older.ToImmutable() };

        IEnumerable<EmmEntry> OfMain(int index)
        {
            var (entry, state) = (_entries[index], _entries[index].State);
            if (state.OwnEffects is { } own)
            {
                return own.Lines.Select(line => line with { Id = state.EffectId });
            }

            // The disk is not asked for one that has an effect of its own: what was there when the project was read is enough.
            var file = entry.Defaults.TryGetValue(entry, out var found) ? found.File == state.DefaultEffect ? null : found.File : state.SameNameEffect;
            return file is null ? [] : [Whole(state, file)];
        }

        IEnumerable<EmmEntry> OfTarget(int index, Offscreen target)
        {
            var state = _entries[index].State;
            if (EffectAssigner.IsMainDefault(target.DefaultEffect, state, target.Owner.Owner == index))
            {
                var lines = OfMain(index).ToArray();
                return Array.Exists(lines, line => line.Material is null && line.Effect != EmmEffect.NotMentioned) ? lines
                    : EffectLayers.Over(lines, [Whole(state, state.DefaultEffect)], state.EffectId);
            }

            var choice = EffectAssigner.Default(target.DefaultEffect, target.Folder, state, target.Owner.Owner == index);
            if (choice.Refused is { } refused)
            {
                problems[(state.EffectId, refused.ToUpperInvariant())] = ReasonFor(refused);
            }

            return [Whole(state, choice.File ?? choice.Refused) with { IsShown = choice.IsHidden ? false : null }];
        }

        static EmmEntry Whole(ObjectState state, string? file) => new(state.EffectId, null, file is null ? EmmEffect.None : EmmEffect.File, file, null);
    }

    /// <summary>
    /// Reads again the effects that these files belong to. While somebody is saving, a file can be half written, empty or gone: as long as the new
    /// state cannot be used, the old one stays. An object that was refused its effect gets it again. The few faults that only show while drawing, see
    /// <see cref="EffectProgram.PrepareLike"/>, put the new state out like one that was never good.
    /// </summary>
    /// <param name="keepsOld">Off, what cannot be used now is not drawn with what it was before either.</param>
    private void Reload(HashSet<string> changed, bool keepsOld = true)
    {
        _textures.TryAgain(changed);
        foreach (var (file, old) in _programs.ToArray())
        {
            if (!Array.Exists(old.Files, changed.Contains))
            {
                continue;
            }

            var next = Read(file, keepsOld ? old.Program : null);
            if (keepsOld && next.Error is { } error && Array.Exists(_entries, entry => entry.Instances.GetValueOrDefault(file) is not null))
            {
                next.Program?.Dispose();
                _warn($"エフェクト「{file}」が変わりましたが、使えないため、前のもので描き続けます。{FileProblem.Reason(error)}");
                _note(EffectNote.Of(file, error, " 前のもので描き続けます。"));
                _programs[file] = old with { Files = [.. old.Files.Union(next.Files, StringComparer.OrdinalIgnoreCase)], Newer = ProblemOf(file, error) };
                continue;
            }

            _programs[file] = next;
            foreach (var entry in _entries)
            {
                if (next.Error is null && entry.Instances.GetValueOrDefault(file) is { } instance)
                {
                    entry.Problems.Remove(file);
                    instance.Renew(next.Program!);
                }
                else
                {
                    entry.Instances.Remove(file);
                }
            }

            old.Program?.Dispose();
        }

        _isCurrent = false;
    }

    /// <summary>An effect as its files are now. Errors of the files are in the result.</summary>
    /// <param name="like">What was read before: then the file must not be empty, and everything that was needed of that one has to work.</param>
    private Loaded Read(string file, EffectProgram? like = null)
    {
        var result = ReadNow(file, like);
        NoteIfItPasses(file, result.Error);
        return result;
    }

    /// <summary>
    /// A file that somebody holds may be right already, and its time may not change any more when he lets go. A compiler that could not be started or was ended from
    /// outside says nothing about the effect. In both cases it is read again soon, if somebody looks at the files at all.
    /// </summary>
    private void NoteIfItPasses(string file, Exception? error)
    {
        if (error is FxException { HostFailure: { } failure } ? !failure.IsLasting : FileWatch.IsHeld(error))
        {
            _again.Add(file);
        }
    }

    private Loaded ReadNow(string file, EffectProgram? like)
    {
        EffectProgram? program = null;
        try
        {
            if (like is not null && new FileInfo(file).Length == 0)
            {
                throw new FxException(file, 0, "中身がありません。");
            }

            program = _read(EffectPath.Openable(file), _hasMipmaps);
            if (like is not null)
            {
                program.PrepareLike(like);
                foreach (var parameter in program.Fx.Params.Where(EffectTarget.IsTarget))
                {
                    _ = TargetSpec.Read(parameter, _screen.Width, _screen.Height, program.Warn);
                }
            }

            return new Loaded(program, null, program.Fx.Dependencies.Append(file).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }
        catch (FxException error)
        {
            return new Loaded(program, error, [.. error.Dependencies.Append(file).Union(program?.Fx.Dependencies ?? [], StringComparer.OrdinalIgnoreCase)]);
        }
        catch (GpuException error) when (GpuException.IsAboutContent(error))
        {
            return new Loaded(program, error, [.. program!.Fx.Dependencies.Append(file).Distinct(StringComparer.OrdinalIgnoreCase)]);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new Loaded(null, error, [file]);
        }
    }

    private static string ProblemOf(string file, Exception error) => error is FxException ? error.Message : $"「{file}」: {FileProblem.Reason(error)}";

    private void WarnAbout(Entry entry, string file, Exception error, bool isStandard)
    {
        entry.Problems[file] = ProblemOf(file, error);
        _warn($"{Path.GetFileName(entry.File)}: エフェクト「{file}」を使えないため、{(isStandard ? "標準の描画にします" : "このエフェクトなしで描きます")}。{FileProblem.Reason(error)}");
        _note(EffectNote.Of(file, error));
    }

    private EffectInstance? Load(int owner, string file)
    {
        var entry = _entries[owner];
        if (!entry.Instances.TryGetValue(file, out var instance))
        {
            if (!_programs.TryGetValue(file, out var loaded))
            {
                _programs.Add(file, loaded = Read(file));
            }

            if ((loaded.Error ?? loaded.Program!.Failure) is { } error)
            {
                WarnAbout(entry, file, error, loaded.Program?.Order is null or EffectOrder.Standard);
            }
            else
            {
                instance = new EffectInstance(loaded.Program!, owner);
                entry.Problems.Remove(file);
            }

            entry.Instances.Add(file, instance);
        }

        if (entry.Used.Add(file) && instance is not null)
        {
            _instances.Add(instance);
        }

        return instance;
    }

    /// <summary>The effect of a material on the main screen (null) or in an offscreen target. Null when nothing is to be drawn.</summary>
    private EffectInstance? EffectOf(int index, int material, Offscreen? offscreen)
    {
        if (!_usesEffects)
        {
            // Also what only an effect hides is there. MMD alone knows nothing of it.
            return _standard;
        }

        var entry = _entries[index];
        var item = entry.State;
        var tab = offscreen?.Tab ?? EffectAssigner.MainTab;
        var choice = (offscreen is not null && item.OwnEffects is { } own && EffectAssigner.IsMainDefault(offscreen.DefaultEffect, item, offscreen.Owner.Owner == index)
            ? EffectAssigner.FindOverOwn(own, tab, material) : EffectAssigner.FindAssigned(item, tab, material)) ?? DefaultOf(index, offscreen);
        if (choice.IsAutomatic)
        {
            choice = DefaultOf(index, offscreen) with { IsHidden = false };
        }

        if (choice.IsHiddenByDefault && DefaultOf(index, offscreen).IsHidden)
        {
            return null;
        }

        if (choice.Refused is { } refused)
        {
            offscreen!.Owner.Program.Warn(ReasonFor(refused));
        }

        return choice.IsHidden ? null : choice.File is null ? _standard : Load(index, choice.File) ?? _standard;
    }

    private static string ReasonFor(string refused) => $"DefaultEffect のエフェクト「{refused}」は、ほかのPCや機器を指しているので読みません。標準の描画にします。";

    /// <summary>For tests: how often it was looked up what an object gets by itself, for which the disk is asked.</summary>
    internal int Lookups { get; private set; }

    /// <summary>For tests: what the material of an object is drawn with in a tab.</summary>
    internal (bool IsShown, string? File) DrawnWith(int index, int material, string tab)
    {
        var effect = EffectOf(index, material, tab == EffectAssigner.MainTab ? null : _offscreens.First(offscreen => offscreen.Tab == tab));
        return (effect is not null, effect is null || effect == _standard ? null : effect.Program.File);
    }

    private EffectAssigner.Choice DefaultOf(int index, Offscreen? offscreen)
    {
        var entry = _entries[index];
        if (!entry.Defaults.TryGetValue(offscreen ?? (object)entry, out var choice))
        {
            Lookups++;
            choice = offscreen is null ? EffectAssigner.MainDefault(entry.State, entry.IsInUse)
                : EffectAssigner.Default(
                    offscreen.DefaultEffect, offscreen.Folder, entry.State, offscreen.Owner.Owner == index, entry.IsInUse);
            entry.Defaults.Add(offscreen ?? (object)entry, choice);
        }

        return choice;
    }

    private void ForgetDefaults()
    {
        foreach (var entry in _entries)
        {
            entry.Defaults.Clear();
        }
    }

    /// <summary>For each material, at least one (a model without materials can still have an effect for the screen).</summary>
    private IEnumerable<EffectInstance> EffectsOf(int index, Offscreen? offscreen) =>
        Enumerable.Range(0, Math.Max(_entries[index].State.Model.Materials.Length, 1)).Select(material => EffectOf(index, material, offscreen)).OfType<EffectInstance>();

    private FrameWork Collect(FrameState state)
    {
        ForgetDefaults();
        var visible = Enumerable.Range(0, state.Objects.Length).Where(i => state.Objects[i].Visible).ToArray();
        var screenEffects = _isPlain ? [] : visible.SelectMany(i => EffectsOf(i, null).Distinct()).Where(effect => effect != _standard).ToArray();
        return new FrameWork(
            state.ShadowMode == ShadowMode.Off ? [] : [.. visible.Where(i => state.Objects[i].HasSelfShadow).SelectMany(i => Materials(state, i, MmdPass.ZPlot, null))],

            // MME starts with the target declared last (recorded with ray-mmd, also for its four shadow maps).
            [.. WithNested([.. Drawn().Reverse()]).Select(offscreen => CreateOffscreen(state, visible, offscreen))],
            [.. OnScreen(EffectOrder.Preprocess)],
            [.. OnScreen(EffectOrder.Postprocess)],
            Contents(state, visible, null));

        // One texture, one drawing: of those who declare a shared one, the first that is there and can be used does it, with
        // its own colours and effects. Without any annotation it is only a reference to somebody else's.
        IEnumerable<Offscreen> Drawn()
        {
            var usable = _offscreens.FindAll(offscreen => screenEffects.Contains(offscreen.Owner));
            return usable.Where(offscreen => !offscreen.Parameter.Shared || offscreen == (
                usable.Find(other => IsSame(other, offscreen) && other.Parameter.Annotations.Length > 0)
                ?? (_offscreens.Exists(other => IsSame(other, offscreen) && other.Parameter.Annotations.Length > 0) ? null : usable.Find(other => IsSame(other, offscreen)))));
        }

        // What an effect reads while it draws into a target is drawn before that target. ASSUMED that among several the one declared last comes first here too: no order was recorded.
        List<Offscreen> WithNested(Offscreen[] outer)
        {
            var (result, seen) = (new List<Offscreen>(), new HashSet<Offscreen>(outer, ReferenceEqualityComparer.Instance));
            foreach (var offscreen in outer)
            {
                Add(offscreen);
            }

            return result;

            void Add(Offscreen offscreen)
            {
                if (_nested.Count > 0)
                {
                    var effects = visible.SelectMany(i => EffectsOf(i, offscreen)).ToHashSet();
                    foreach (var inner in Enumerable.Reverse(_nested).Where(inner => effects.Contains(inner.Owner)))
                    {
                        if (!seen.Contains(inner) && !seen.Any(other => IsSame(inner, other)))
                        {
                            seen.Add(inner);
                            Add(inner);
                        }
                    }
                }

                result.Add(offscreen);
            }
        }

        static bool IsSame(Offscreen a, Offscreen b) => a.Parameter.Shared && b.Parameter.Shared && a.Parameter.Name == b.Parameter.Name;

        IEnumerable<DrawItem> OnScreen(EffectOrder order) => screenEffects.Where(effect => effect.Program.Order == order)
            .Select(effect => Item(effect.Owner, 0, MmdPass.Object, effect) ?? Item(effect.Owner, 0, MmdPass.ObjectSs, effect)).OfType<DrawItem>();
    }

    private OffscreenWork CreateOffscreen(FrameState state, int[] visible, Offscreen offscreen)
    {
        var (notes, warn) = (offscreen.Parameter.Annotations, (Action<string>)offscreen.Owner.Program.Warn);
        var color = SemanticBinder.Numbers(notes, "ClearColor", 4, warn);
        return new OffscreenWork(
            offscreen.Owner.Owner, offscreen.Owner.Targets[offscreen.Parameter.Name], color is [var r, var g, var b, var a, ..] ? new Vector4(r, g, b, a) : default,
            SemanticBinder.Numbers(notes, "ClearDepth", 1, warn)?[0] ?? 1, Contents(state, visible, offscreen));
    }

    /// <summary>All objects in MMD's order.</summary>
    private DrawItem[] Contents(FrameState state, int[] visible, Offscreen? offscreen)
    {
        var firstModel = Array.FindIndex(_entries, entry => !entry.State.Model.IsAccessory);
        firstModel = firstModel < 0 ? _entries.Length : firstModel;
        var accessories = visible.Where(i => _entries[i].State.Model.IsAccessory).ToArray();
        var models = visible.Where(i => !_entries[i].State.Model.IsAccessory).ToArray();
        return
        [
            .. accessories.Where(i => i < firstModel).SelectMany(Body),
            .. state.GroundShadow ? accessories.Concat(models).Where(i => state.Objects[i].HasGroundShadow).SelectMany(i => Materials(state, i, MmdPass.Shadow, offscreen)) : [],
            .. models.SelectMany(Body),
            .. models.SelectMany(i => Materials(state, i, MmdPass.Edge, offscreen)),
            .. accessories.Where(i => i > firstModel).SelectMany(Body),
        ];

        // As recorded, the setting alone decides, not whether the material receives shadows. For an accessory its own switch counts too.
        IEnumerable<DrawItem> Body(int index) =>
            Materials(state, index, state.ShadowMode == ShadowMode.Off || !state.Objects[index].HasSelfShadow ? MmdPass.Object : MmdPass.ObjectSs, offscreen);
    }

    private IEnumerable<DrawItem> Materials(FrameState state, int index, MmdPass pass, Offscreen? offscreen)
    {
        var materials = _entries[index].State.Model.Materials;
        for (var i = 0; i < materials.Length; i++)
        {
            var flags = materials[i].Flags;
            var isWanted = pass switch
            {
                MmdPass.ZPlot => (flags & MaterialFlags.SelfShadowMap) != 0,
                MmdPass.Shadow => (flags & MaterialFlags.GroundShadow) != 0,
                MmdPass.Edge => (flags & MaterialFlags.Edge) != 0,
                _ => true,
            };
            if (materials[i].IndexCount == 0 || !isWanted || EffectOf(index, i, offscreen) is not { } effect || effect.Program.Order != EffectOrder.Standard)
            {
                continue;
            }

            if (effect.Program.IsScene && (i > 0 || pass is not (MmdPass.Object or MmdPass.ObjectSs)))
            {
                continue;
            }

            if (_isPlain)
            {
                if (effect.Program.IsScene)
                {
                    continue;
                }

                effect = _standard;
            }

            // An opacity of 0 changes nothing here: as recorded, MMD then still draws the outline and the shadows, and the body,
            // which its alpha test drops.
            if ((Item(index, i, pass, effect) ?? Item(index, i, pass, _standard)) is { Technique.Passes.Length: > 0 } item)
            {
                yield return item;
            }
        }
    }

    /// <summary>Null when the effect has no technique for this.</summary>
    private DrawItem? Item(int index, int material, MmdPass pass, EffectInstance effect)
    {
        var item = _entries[index].State;
        var model = material < item.Model.Materials.Length ? item.Model.Materials[material] : new Material();
        var (hasTexture, hasSphere, usesToon) = (_textures.HasTexture(item, model), _textures.HasSphere(item, model), !item.Model.IsAccessory);
        try
        {
            return effect.Program.Prepare(pass, material, hasTexture, hasSphere, usesToon) is not { } technique ? null
                : new DrawItem(index, material, pass, effect, technique, technique.NeedsStandard ? _standard.Program.Prepare(pass, material, hasTexture, hasSphere, usesToon) : null);
        }
        catch (FxException error)
        {
            throw new EffectFailure(effect, error);
        }
    }
}
