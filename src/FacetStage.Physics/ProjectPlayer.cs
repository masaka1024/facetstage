#nullable enable
using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Physics;

/// <summary>
/// A project as what a renderer draws, with physics. The same project and the same frames always give the same pictures: while it plays no real time gets in. Not for use
/// by several threads at once.
/// <para>
/// <see cref="Use"/> takes the project after an edit, for the next picture. The objects and <see cref="FrameState.Film"/> stay the same, so a renderer goes on with the effects and all that they
/// have gathered. While the project is stopped the bodies then follow the edit in real time.
/// </para>
/// </summary>
public sealed class ProjectPlayer
{
    /// <summary>Physics goes over all frames up to here, one second; beyond that it begins anew, as it takes longer than the pictures could wait.</summary>
    private const float MostFrames = FrameTime.PerSecond;

    private readonly PhysicsMode? _mode;
    private Project _project;

    /// <summary>In the order of drawing.</summary>
    private ObjectState[] _objects;
    private ImmutableArray<EffectTab> _effectTabs;

    /// <summary>Those of the project, each with its place in <see cref="_objects"/>.</summary>
    private (ObjectState State, PlayedModel Model)[] _models = [];
    private (ObjectState State, ProjectAccessory Accessory)[] _accessories = [];
    private readonly Func<double> _clock;
    private readonly double _opened;

    /// <summary>When the last picture was asked for.</summary>
    private double _asked;

    /// <summary>The frame of the last picture; null when the next one begins anew. And whether it was one of a film.</summary>
    private float? _shown;
    private bool _wasPlaying;
    private object? _film;

    /// <summary>Whether <see cref="Physics"/> has shown nothing yet. That is no other film: what effects have gathered stays.</summary>
    private bool _isPhysicsNew;

    /// <summary>Whether <see cref="Evaluate(double, bool, PoseSource)"/> was begun and has not come to its end.</summary>
    private bool _isUnfinished;

    /// <param name="mode">Instead of that of the project.</param>
    /// <param name="clock">Seconds from any time on, for what effects show while the project is stopped; for tests, normally the time of the PC.</param>
    public ProjectPlayer(Project project, PhysicsMode? mode = null, Func<double>? clock = null)
    {
        (_project, _mode) = (project, mode);
        _clock = clock ?? (static () => Stopwatch.GetElapsedTime(0).TotalSeconds);
        _opened = _asked = _clock();
        Physics = new ProjectPhysics(project, mode);
        Size = (project.Width, project.Height);
        TakeObjects(project);
        _objects = Arrange();
    }

    /// <summary>Where a player was, to go back to: see <see cref="Last"/>. It is good until the second picture after it.</summary>
    public sealed class Place
    {
        internal Place(ProjectPlayer player) =>
            (Project, Physics, Shown, WasPlaying, Film, Models, Accessories) = (player._project, player.Physics, player._shown, player._wasPlaying, player._film, player._models, player._accessories);

        public Project Project { get; }

        internal ProjectPhysics Physics { get; }

        internal float? Shown { get; }

        internal bool WasPlaying { get; }

        internal object? Film { get; }

        /// <summary>What effects have gathered for an object that has gone since is there again with it.</summary>
        internal (ObjectState State, PlayedModel Model)[] Models { get; }

        internal (ObjectState State, ProjectAccessory Accessory)[] Accessories { get; }

        internal bool IsThatOf(ProjectPlayer player) =>
            Project == player._project && Physics == player.Physics && Shown == player._shown && WasPlaying == player._wasPlaying && Film == player._film && Models == player._models && Accessories == player._accessories;
    }

    /// <summary>After the last picture that came to its end; null before the first.</summary>
    public Place? Last { get; private set; }

    /// <summary>
    /// Ends a picture that takes too long: between two steps of the engine, and between two models whose bones are calculated. Then <see cref="Evaluate(double, bool, PoseSource)"/> throws an
    /// <see cref="OperationCanceledException"/>, and <see cref="GoBack"/> has to follow. One step to the next frame is not ended when the picture before was quick.
    /// </summary>
    public CancellationToken Cancel
    {
        get;
        set
        {
            field = value;
            Physics.Cancel = value;
        }
    }

    /// <summary>For tests: before each step of the engine.</summary>
    public Action? Stepping
    {
        get;
        set
        {
            field = value;
            Physics.Stepping = value;
        }
    }

    /// <summary>
    /// The picture after this place is not wanted: <see cref="Cancel"/> has ended it, or it could not be drawn. The bodies are where they were then, so nothing has to come to rest again, and what effects
    /// have gathered stays.
    /// </summary>
    /// <param name="project">The one of that place, or an edit of it that no picture had.</param>
    public void GoBack(Place before, Project project)
    {
        if (_isUnfinished || Physics != before.Physics)
        {
            before.Physics.GoBack();
            before.Physics.Solved = Math.Max(before.Physics.Solved, Physics.Solved);
            (before.Physics.Cancel, before.Physics.Stepping, before.Physics.FollowsFrameRate) = (Cancel, Stepping, FollowsFrameRate);
            (Physics, _shown, _wasPlaying, _film) = (before.Physics, before.Shown, before.WasPlaying, before.Film);
            (_isUnfinished, _isPhysicsNew) = (false, false);
        }

        Physics.Use(project);
        _isPhysicsNew |= project.Document.IsPutAnewSince(before.Project.Document);
        (_project, _models, _accessories) = (project, before.Models, before.Accessories);
        TakeObjects(project);
        _objects = Arrange();
    }

    /// <summary>An object for each model and accessory: the one that is there already, with all that a renderer has gathered for it, or a new one.</summary>
    private void TakeObjects(Project project)
    {
        var effects = ProjectEffects.Of(project);
        var (models, accessories) = (_models, _accessories.ToList());
        _models = [.. project.Models.Select(model => (With(Array.Find(models, m => m.Model.Model == model.Model).State ?? New(model.File, model.Model), false, model.Index), model))];
        _accessories = [.. project.Accessories.Select(accessory => (With(Known(accessory) ?? New(accessory.File, new SceneModel(accessory.Data)), true, accessory.Index), accessory))];

        static ObjectState New(string file, SceneModel pose) => new() { File = file, Pose = pose, World = Matrix4x4.Identity };

        ObjectState? Known(ProjectAccessory accessory) =>
            accessories.Find(a => a.Accessory.Source.Number == accessory.Source.Number && a.Accessory.Data == accessory.Data && a.Accessory.File == accessory.File).State;

        ObjectState With(ObjectState state, bool isAccessory, int index)
        {
            (state.Effects, state.OwnEffects, state.DefaultEffect, state.SameNameEffect) = effects[new ProjectObject(isAccessory, index)];
            return state;
        }
    }

    /// <summary>Gives the objects what the project says of them at all times, and puts them into MMD's order: the accessories before the models, the models, the other accessories.</summary>
    private ObjectState[] Arrange()
    {
        var ids = ProjectEffects.IdsOf(_project.Document);
        _effectTabs = ProjectEffects.TabsOf(_project, ids);
        foreach (var (state, model) in _models)
        {
            state.EffectId = ids[new ProjectObject(false, model.Index)];
            (state.IsAdditive, state.EdgeSize, state.HasModelSelfShadow) = (model.Source.IsAdditive, model.Source.EdgeSize, model.Source.HasSelfShadow);
        }

        foreach (var (state, accessory) in _accessories)
        {
            state.EffectId = ids[new ProjectObject(true, accessory.Index)];
            state.IsAdditive = accessory.Source.IsAdditive;
        }

        var accessories = _accessories.OrderBy(item => item.Accessory.Source.DrawOrder).ToLookup(item => item.Accessory.Source.DrawOrder < _project.Document.Settings.FirstAccessoryAfterModels, item => item.State);
        return [.. accessories[true], .. _models.OrderBy(item => item.Model.Source.DrawOrder).Select(item => item.State), .. accessories[false]];
    }

    /// <summary>Another one when <see cref="Use"/> brought another mode or floor.</summary>
    public ProjectPhysics Physics { get; private set; }

    /// <summary>Of the next picture; that of the project unless somebody sets another one.</summary>
    public (int Width, int Height) Size { get; set; }

    /// <summary>What the user has switched beside the project; it counts from the next picture on.</summary>
    public PlayOptions Options { get; set; } = PlayOptions.Usual;

    /// <summary>
    /// How many pictures a second a film has that is written into a file; null as usual. Then what has passed for effects is just the time between two pictures, for the first one too. Only
    /// what asks for SyncInEditMode has 0 there, as recorded from MMD. What MMD gives to the others for its first picture comes from a clock and is another number each time, so it is not copied.
    /// </summary>
    public int? PerSecond
    {
        get;
        init
        {
            field = value;
            Physics.PerSecond = value;
        }
    }

    /// <summary>
    /// For a window: what hangs on a swinging bone follows it as late as in MMD's, which hangs on how many pictures a second the project wants, see <see cref="ProjectPhysics.FollowsFrameRate"/>. Off as usual.
    /// </summary>
    public bool FollowsFrameRate
    {
        get;
        set
        {
            field = value;
            Physics.FollowsFrameRate = value;
        }
    }

    /// <summary>Whether <see cref="FrameState.HasAxes"/> says what the project does; else it is off. Of the next picture.</summary>
    public bool ShowsAxes { get; set; }

    /// <summary>剛体位置初期化: with the next picture the bodies begin anew from the pose that it shows. That is no other film.</summary>
    public void ResetBodies() => _isPhysicsNew = true;

    /// <summary>The next picture begins anew, however near it is to the last one.</summary>
    public void Jump() => _shown = null;

    /// <summary>
    /// The project after an edit; it counts from the next picture on. Physics goes on from where it is, except when its mode or its floor was changed, or
    /// a motion or a pose came out of a file (<see cref="Formats.PmmDocument.PutAnew"/>): then it begins anew.
    /// ASSUMED: that MMD does so too with another mode or floor.
    /// </summary>
    /// <param name="project">Made with <see cref="Project.With"/> of the present one, or with <see cref="Project.For"/>: with other objects physics begins anew, and those that stay are the same.</param>
    public void Use(Project project)
    {
        if (project == _project)
        {
            return;
        }

        if (!project.Models.Select(m => m.Model).SequenceEqual(_project.Models.Select(m => m.Model)) || !project.Accessories.Select(Named).SequenceEqual(_project.Accessories.Select(Named)))
        {
            Renew(project, _mode);
            _project = project;
            TakeObjects(project);
            _objects = Arrange();
            return;
        }

        var (before, after) = (_project.Document.Settings, project.Document.Settings);
        if (before.HasPhysicsFloor != after.HasPhysicsFloor || (_mode is null && before.PhysicsMode != after.PhysicsMode))
        {
            Renew(project, _mode);
        }
        else
        {
            Physics.Use(project);
        }

        _isPhysicsNew |= project.Document.IsPutAnewSince(_project.Document);
        var hasOtherEffects = project.Effects != _project.Effects || project.EffectsBeside != _project.EffectsBeside;
        _project = project;
        for (var i = 0; i < _models.Length; i++)
        {
            _models[i].Model = project.Models[i];
        }

        for (var i = 0; i < _accessories.Length; i++)
        {
            _accessories[i].Accessory = project.Accessories[i];
        }

        if (hasOtherEffects)
        {
            TakeObjects(project);
        }

        _objects = Arrange();

        static (int Number, ModelData Data) Named(ProjectAccessory accessory) => (accessory.Source.Number, accessory.Data);
    }

    /// <summary>
    /// For the next picture, when a film begins or another frame is shown: 再生時は常にオン/オフモードにする has a mode of its own while it plays. Where the film stops nothing changes yet, so that the
    /// pose which it has reached stays. ASSUMED, as nobody recorded this switch; its name says "always", so it counts for 演算しない too.
    /// </summary>
    private void ChooseMode(bool isPlaying, bool begins)
    {
        PhysicsMode? own = _mode ?? (Options.OnOffWhilePlaying && isPlaying ? PhysicsMode.PlayingOnly : null);
        if ((isPlaying || begins) && (own ?? ProjectPhysics.ModeOf(_project)) != Physics.Mode)
        {
            Renew(_project, own);
        }
    }

    private void Renew(Project project, PhysicsMode? mode)
    {
        Physics = new ProjectPhysics(project, mode) { Time = Physics.Time, Solved = Physics.Solved, PerSecond = Physics.PerSecond, FollowsFrameRate = FollowsFrameRate, Cancel = Cancel, Stepping = Stepping };
        _isPhysicsNew = true;
    }

    /// <inheritdoc cref="Evaluate(double, bool, PoseSource)"/>
    public FrameState Evaluate(double frame, bool playing) => Evaluate(frame, playing, PoseSource.Motion);

    /// <summary>
    /// The scene at a frame. Everything in it is valid until the next call. While it plays, physics goes over all frames since the last picture; it begins anew where
    /// <see cref="Jump"/> was called, when the frame goes back or on by more than a second, and at each other frame while the project is stopped.
    /// The first picture after a film still belongs to it: physics goes on to there, so that the pose stays which the film has reached. A film that stops between two frames can also go
    /// back to the one before, as it was there: that is no new begin, nor is it when it plays on from there at once.
    /// </summary>
    /// <param name="playing">
    /// Also for pictures that are written to files. For effects the frame then is the time, and what has passed is what lies between two pictures; for the first one it is one frame.
    /// While the project is stopped, what does not ask for SyncInEditMode follows the clock instead, as in the recording effects_misc_stopped. ASSUMED: it counts from when the project was opened.
    /// </param>
    /// <param name="source"><see cref="PoseSource.Now"/> only while the project is stopped at the frame of its <see cref="Formats.PmmSettings.CurrentFrame"/>.</param>
    public FrameState Evaluate(double frame, bool playing, PoseSource source)
    {
        _isUnfinished = true;
        var at = double.IsFinite(frame) ? (float)Math.Max(frame, 0) : 0;
        var elapsed = 1f / FrameTime.PerSecond;
        var now = _clock();
        var clock = new ClockTime((float)(now - _opened), (float)(now - _asked));
        _asked = now;
        var settles = _wasPlaying && at < _shown && at >= MathF.Floor(_shown.Value);
        var begins = _shown is null || (at < _shown && !settles) || at - _shown > MostFrames || (!playing && !_wasPlaying && at != _shown);
        ChooseMode(playing, begins);
        if (begins || _shown is not { } shown)
        {
            Physics.Jump(at, source);
            _film = new object();
        }
        else
        {
            elapsed = FrameTime.ToSeconds(Math.Max(at - shown, 0));
            if (_isPhysicsNew)
            {
                Physics.Jump(at, source);
            }
            else if (at > shown)
            {
                Physics.Play(at, source);
            }
            else
            {
                if (settles)
                {
                    Physics.Settle(at);
                }

                Physics.Stand(playing ? null : clock.Elapsed, source);
            }
        }

        (_shown, _wasPlaying, _isPhysicsNew) = (at, playing, false);
        ClockTime? shownClock = playing ? null : clock;
        if (playing && PerSecond is { } perSecond)
        {
            var between = 1f / perSecond;
            elapsed = begins ? 0 : between;
            shownClock = begins ? new ClockTime(FrameTime.ToSeconds(at), between) : null;
        }

        var isNow = source == PoseSource.Now;
        foreach (var (state, model) in _models)
        {
            state.Visible = model.Model.Visible;
        }

        foreach (var (state, accessory) in _accessories)
        {
            var values = isNow ? accessory.Now(BoneWorlds.Solved) : accessory.At(at, BoneWorlds.Solved);
            (state.World, state.Panel, state.Visible) = (values.World, values, values.IsVisible);
        }

        var settings = _project.Document.Settings;
        var shadow = isNow ? ProjectSelfShadow.Of(settings, _project.SelfShadow.At(at)) : _project.SelfShadow.At(at);
        var capture = (ScreenCapture)settings.ScreenCapture is var set and (ScreenCapture.Whole or ScreenCapture.Middle or ScreenCapture.Film) ? set : ScreenCapture.Off;

        // Not that of the picture, which is less exact: a film would show the picture before.
        var film = _project.Film is { } file && (settings.Film.IsShown || capture == ScreenCapture.Film)
            ? new BackdropState(file, true, settings.Film.X, settings.Film.Y, settings.Film.Size, at > 0 ? frame / FrameTime.PerSecond : 0) : null;
        _isUnfinished = false;
        if (Last?.IsThatOf(this) != true)
        {
            Last = new Place(this);
        }

        return new FrameState
        {
            Width = Size.Width,
            Height = Size.Height,
            Antialias = Options.Antialiases,
            ModelOpacity = Options.ModelOpacity,
            HasFineShadows = Options.HasFineShadows,
            UsesEffects = Options.UsesEffects,
            IsWireframe = Options.IsWireframe,
            HasMipmaps = Options.HasMipmaps,
            EffectTabs = _effectTabs,
            Camera = (isNow ? _project.Camera.Now(at, BoneWorlds.Solved) : _project.Camera.At(at, BoneWorlds.Solved)).ToCamera((float)Size.Width / Size.Height),
            Light = (isNow ? ProjectLight.Of(_project.Document.LightNow) : _project.Light.At(at)).ToLight(),
            Objects = _objects,
            Time = FrameTime.ToSeconds(at),
            Elapsed = playing ? elapsed : 0,
            Clock = shownClock,
            ShadowMode = settings.ShowsSelfShadow ? shadow.Mode : ShadowMode.Off,
            ShadowDistance = shadow.Distance,
            GroundShadow = settings.ShowsGroundShadow,
            GroundShadowStrength = settings.GroundShadowStrength,
            IsGroundShadowTransparent = settings.IsGroundShadowTransparent,
            PmdEdgeColor = new Vector3(settings.EdgeColor.Red, settings.EdgeColor.Green, settings.EdgeColor.Blue) / 255,
            Background = settings.HasBlackBackground ? Vector3.Zero : Vector3.One,
            HasAxes = ShowsAxes && settings.ShowsAxes,
            ScreenCapture = capture,
            Backdrops = Backdrops(film),
            CapturedFilm = capture == ScreenCapture.Film ? film : null,
            Film = _film,
        };
    }

    /// <summary>MMD draws the film over the still picture.</summary>
    /// <param name="film">Null when nothing needs it.</param>
    private ImmutableArray<BackdropState> Backdrops(BackdropState? film)
    {
        var settings = _project.Document.Settings;
        var picture = _project.Picture is { } file && settings.Picture.IsShown ? new BackdropState(file, false, settings.Picture.X, settings.Picture.Y, settings.Picture.Size, 0) : null;
        film = settings.Film.IsShown ? film : null;
        return (picture, film) switch
        {
            (null, null) => [],
            (null, _) => [film],
            (_, null) => [picture],
            _ => [picture, film],
        };
    }
}
