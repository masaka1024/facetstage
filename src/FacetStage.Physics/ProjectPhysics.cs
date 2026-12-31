#nullable enable
using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Physics;

/// <summary>
/// Plays a project with physics: used in place of <see cref="Scene.Project.Solve"/>, after which all models have their matrices.
/// <para>
/// What a picture shows depends on the project, on its frame, and on the frame at which playing began: that is where <see cref="Jump"/> went last, or
/// where <see cref="Play"/> had to begin anew. It does not depend on which pictures were shown on the way, on how long anything took, nor on what other
/// threads do. For that, physics goes from one whole frame to the next in steps of 1/30 second, all of them, whatever is shown; a picture between two
/// frames mixes the two. A film that is written into a file is another matter, see <see cref="PerSecond"/>. Not for use by several threads at once.
/// </para>
/// <para>
/// Edits are the exception: after <see cref="Use"/> the bodies stay where they are, and <see cref="Stand"/> lets them go on from there, as in MMD, for as much time as really passes.
/// </para>
/// <para>
/// All models are in one world, because in MMD they touch each other. Confirmed by sample2_physics and sample3_physics: the long hair of a model that
/// dances beside another goes 0.1 to 0.7 deep into the legs of that one, for 1 to 5 frames, as a body does that is pushed out again; with a world for
/// each model it goes 2.2 deep for 14 to 37 frames. So the models cannot be calculated at the same time, and their order in the project counts.
/// </para>
/// </summary>
public sealed class ProjectPhysics
{
    private const float FrameTime = 1 / 30f;

    /// <summary>
    /// MMD goes on calculating while it stands (except in <see cref="PhysicsMode.Trace"/>), so that hair has come to rest when a film begins: in physics_1
    /// it hangs at frame 0, up to 2.3 units from the pose of the file. This is how many frames we wait for that; MMD waits for the user.
    /// </summary>
    private const int FramesToSettle = 60;

    /// <summary>While it stands: one step of the engine, and how many at most in one picture, so that a slow one does not make the next one slower still.</summary>
    private const float HalfFrame = FrameTime / 2;
    private const int MostSteps = 4;

    /// <summary>A picture that takes longer is slow: see <see cref="_isSlow"/>.</summary>
    private static readonly TimeSpan SlowPicture = TimeSpan.FromMilliseconds(100);

    private readonly PhysicsSpace _space = new();
    private readonly ModelPhysics?[] _models;

    /// <summary>For each model, whether its bodies are those of the frame <see cref="_at"/>; not while it is hidden.</summary>
    private readonly bool[] _isRunning;
    private readonly List<string> _warnings = [];
    private readonly SceneModel[] _poses;

    /// <summary>For <see cref="Bodies"/> without physics; null until somebody asks.</summary>
    private ModelPhysics?[]? _resting;

    /// <summary>Of the last begin that was calculated.</summary>
    private readonly RememberedRest _rest = new();

    /// <summary>The frame up to which physics has gone, and what was shown last; -1 before the beginning.</summary>
    private int _at = -1;
    private float _shown = -1;

    /// <summary>With <see cref="PerSecond"/>: the frame of the first picture.</summary>
    private float _first;
    private Vector3 _gravity;
    private Vector3 _shownGravity;
    private bool _hasToldCut;

    /// <summary>What the noise of the gravity begins with: the same for the same models with bodies, whatever else is edited or added.</summary>
    private readonly ulong _seed;

    /// <summary>From what the values of the asked frame are taken. All frames on the way to it are always of the motion.</summary>
    private PoseSource _source;

    /// <summary>Whether there is a project that was not shown yet.</summary>
    private bool _isEdited;

    /// <summary>The one that was shown last, which an edit is compared with; null before the first picture.</summary>
    private Project? _shownProject;

    /// <summary>After an edit: how many steps are left until all is at rest again, and the time that passed but has no step yet.</summary>
    private int _stepsLeft;
    private float _waiting;
    private readonly RememberedInputs _inputs = new();

    /// <summary>
    /// How many pictures a second a film has that is written into a file; null as usual. Then physics goes on from picture to picture as MMD's does, always by whole steps of 1/60 second: up to the picture i, counted
    /// from 0, there are 60 * i / PerSecond of them, rounded up. In each the bones are where the keys have them at its own time, but not after the picture. What the last step gives is shown as it is, and what hangs
    /// on a swinging bone follows it one picture late. Confirmed by the recording film, with 24, 30 and 60 pictures a second. ASSUMED: all other numbers. With more than 60 some pictures have no step, and what
    /// swings stands still in them.
    /// </summary>
    internal int? PerSecond { get; set; }

    /// <summary>
    /// For a window: what hangs on a swinging bone follows it as late as in MMD's window, by one of as many pictures as the project wants in a second. Confirmed by the recording rate60: 1/30 second with 30, 1/60 with 60,
    /// and without a limit, where MMD drew over 500, nothing to be seen. ASSUMED: other numbers. False, as usual: 1/30. The bodies are the same with each. Not with <see cref="PerSecond"/>, which has a delay of its own.
    /// </summary>
    internal bool FollowsFrameRate { get; set; }

    /// <summary>How many frames the swing is behind the picture, at most 1. While it stands physics goes on by half frames, and it is one of them, which are the whole frames of the memory then.</summary>
    private float Late => !FollowsFrameRate || PerSecond is not null || _hasStood ? 1 : Project.Document.Settings.FrameRate is > 0 and <= 60 and var rate ? Math.Min(FrameTimePerSecond / rate, 1) : 0;

    private const float FrameTimePerSecond = Scene.FrameTime.PerSecond;

    /// <summary>Whether the last step was one while it stood; and the delay of what is shown.</summary>
    private bool _hasStood;
    private float _shownLate = 1;

    /// <summary>For a measurement: gets the time that the steps of physics take. Null, as usual, to measure nothing.</summary>
    public StepTime? Time { get; set; }

    /// <summary>What <see cref="GoBack"/> goes back to, whether that counts, and whether the bodies are in it.</summary>
    private readonly RememberedContacts _keptContacts = new();
    private Numbers _keptNumbers;
    private ModelPhysics.Kept[] _keptModels = [];
    private bool[] _keptRunning = [];
    private bool _isUnfinished, _hasKeptBodies;

    /// <summary>Whether <see cref="Cancel"/> is listened to: not where nothing could bring the bodies back.</summary>
    private bool _mayStop;

    /// <summary>Whether the last picture took so long that the next one is worth a copy of the bodies.</summary>
    private bool _isSlow;

    /// <summary>Whether something else has posed the models since the last picture.</summary>
    private bool _isSpoilt;

    /// <summary>
    /// See <see cref="ProjectPlayer.Cancel"/>. Then <see cref="Jump"/>, <see cref="Play"/>, <see cref="Settle(float)"/> or <see cref="Stand"/> throws, and <see cref="GoBack"/> has to follow. One step to
    /// the next frame is not ended when the one before was quick: a copy of the bodies for each picture of a film would be for nothing.
    /// </summary>
    internal CancellationToken Cancel { get; set; }

    /// <summary>For tests: before each step of the engine.</summary>
    internal Action? Stepping { get; set; }

    /// <param name="mode">Instead of that of the project.</param>
    public ProjectPhysics(Project project, PhysicsMode? mode = null)
    {
        Project = project;
        _poses = [.. project.Models.Select(model => model.Model)];
        Mode = mode ?? ModeOf(project);
        _models = new ModelPhysics?[project.Models.Length];
        _isRunning = new bool[_models.Length];
        if (Mode == PhysicsMode.Off)
        {
            return;
        }

        _seed = GravityNoise.SeedOf(project.Models.Where(model => model.Model.Data.RigidBodies.Length > 0).Select(model => model.Model.Data.Name));
        for (var i = 0; i < _models.Length; i++)
        {
            var physics = new ModelPhysics(project.Models[i].Model.Data, _space) { FollowsKeysWithoutPhysics = Mode != PhysicsMode.Always };
            _warnings.AddRange(physics.Warnings);
            _models[i] = physics;
        }

        if (project.Document.Settings.HasPhysicsFloor)
        {
            _space.AddFloor();
        }
    }

    /// <summary>
    /// 剛体表示: the bodies of all models that are shown, where they were in the last picture. Only this makes anything for it; whoever does not ask pays nothing. Where they stand with
    /// <see cref="PhysicsMode.Off"/>, says <see cref="MmdAssumptions.BodiesStayWithoutPhysics"/>.
    /// </summary>
    public ImmutableArray<BodyMark> Bodies()
    {
        var marks = ImmutableArray.CreateBuilder<BodyMark>();
        for (var i = 0; i < _poses.Length; i++)
        {
            if (!_poses[i].Visible)
            {
                continue;
            }

            if (_models[i] is { } physics)
            {
                physics.AddBodies(marks, i, _isRunning[i] && PerSecond is null ? 1 - (_at - _shown) : 1);
                continue;
            }

            // They are in no world with others, and nothing ever moves them but this.
            _resting ??= new ModelPhysics?[_poses.Length];
            var resting = _resting[i] ??= new ModelPhysics(_poses[i].Data);
            if (!MmdAssumptions.BodiesStayWithoutPhysics)
            {
                resting.Reset(_poses[i]);
            }

            resting.AddBodies(marks, i, 1);
        }

        return marks.ToImmutable();
    }

    /// <summary>The one that the project asks for.</summary>
    internal static PhysicsMode ModeOf(Project project) => project.Document.Settings.PhysicsMode is >= 0 and <= 3 and var number ? (PhysicsMode)number : PhysicsMode.PlayingOnly;

    /// <summary>For tests: with which the last step was calculated.</summary>
    internal Vector3 Gravity => _gravity;

    /// <summary>For tests. False: also a begin that is the same as the last one is calculated, which takes long and gives the same.</summary>
    internal bool RemembersRest { get; init; } = true;

    public Project Project { get; private set; }
    public PhysicsMode Mode { get; }

    /// <summary>Another number whenever the pose that is shown was calculated.</summary>
    public long Solved { get; internal set; }

    /// <summary>For the user. Grows while playing: by two lines at most for each model, and by one when IK had to be given up.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>For each model of the project; null when there is no physics at all.</summary>
    internal IReadOnlyList<ModelPhysics?> Models => _models;

    /// <summary>
    /// Begins anew at a frame: puts all bodies to the pose that its keys give, and lets them come to rest there as MMD does while it stands. When that is where the last begin was,
    /// what came of it is put back; so a film that is repeated goes on without a break.
    /// </summary>
    /// <param name="source"><see cref="PoseSource.Now"/> only for a whole frame.</param>
    public void Jump(float frame, PoseSource source = PoseSource.Motion)
    {
        var start = Begin();
        JumpTo(frame, source);
        End(start);
    }

    private void JumpTo(float frame, PoseSource source)
    {
        KeepBodies(isLong: true);
        frame = Clean(frame);
        (_source, _stepsLeft, _waiting, _hasStood) = (source, 0, 0, false);
        _at = (int)frame;
        (_shown, _first) = (frame, frame);
        if (Mode != PhysicsMode.Off)
        {
            Array.Clear(_isRunning);
            foreach (var physics in _models)
            {
                physics!.ForgetPoses();
                physics.Swing.Forget();
            }

            // The bodies begin where the bones are while physics has nothing yet, so where IK takes them: the hair of the samples, アリシア and V4X rests a little nearer to MMD's then than from
            // the keys alone. From there on physics has these bones, and what they hang on stands as in MMD, where IK leaves them alone.
            SolveBeforePhysics(_at);
            for (var i = 0; i < _models.Length; i++)
            {
                if (Project.Models[i].Model.Visible)
                {
                    _isRunning[i] = true;
                    _models[i]!.Reset(Project.Models[i].Model);
                }
            }

            SolveBeforePhysics(_at);
            _gravity = GravityAt(_at);

            if (Mode == PhysicsMode.Trace)
            {
                // The recording physics_3 shows at frame 0 the pose of the file and one step of 1/60, half of what a frame takes.
                StepAll(HalfFrame);
            }
            else
            {
                Settle();
            }

            // At rest all hangs on where physics has its parent now. MMD's first picture is so in all modes, with Trace to 0.000002 (physics_3).
            Finish(1);
            for (var i = 0; i < _models.Length; i++)
            {
                if (_isRunning[i])
                {
                    _models[i]!.Swing.Stand(_poses[i]);
                }
            }

            GoTo(frame);
        }

        Show(frame);
    }

    /// <summary>
    /// Goes on to a frame, over all that lie between. Begins anew there if this is the first one or lies before the last one, as at the end of a loop.
    /// </summary>
    /// <param name="source">As for <see cref="Jump"/>.</param>
    public void Play(float frame, PoseSource source = PoseSource.Motion)
    {
        var start = Begin();
        PlayTo(Clean(frame), source);
        End(start);
    }

    private void PlayTo(float frame, PoseSource source)
    {
        if (_shown < 0 || frame < _shown)
        {
            JumpTo(frame, source);
            return;
        }

        KeepBodies(isLong: frame - _at > 1);
        (_source, _stepsLeft, _waiting) = (PoseSource.Motion, 0, 0);
        if (PerSecond is { } perSecond)
        {
            GoToPicture(frame, perSecond);
        }
        else
        {
            GoTo(frame);
        }

        (_shown, _source) = (frame, source);
        Show(frame);
    }

    /// <summary>The project after an edit: it counts from the next picture on. No body moves by this.</summary>
    /// <param name="project">Made with <see cref="Scene.Project.With"/> of the present one, so with the same models; and with the same mode and floor.</param>
    public void Use(Project project)
    {
        for (var i = 0; i < _poses.Length; i++)
        {
            if (project.Models.Length != _poses.Length || project.Models[i].Model != _poses[i])
            {
                throw new ArgumentException("The project has other models.", nameof(project));
            }
        }

        _isEdited |= project != Project;
        Project = project;
    }

    /// <summary>
    /// Goes back within the frame that physics has reached last, to where a film stops. All is shown as it was there on the way; no body moves.
    /// An edit since the last picture is not in it yet: <see cref="Stand"/> finds it, as when it comes later.
    /// </summary>
    /// <param name="frame">Not before the whole frame at or before the shown one.</param>
    public void Settle(float frame)
    {
        frame = Clean(frame);
        if (_shown < 0 || frame > _shown || frame < MathF.Floor(_shown))
        {
            throw new ArgumentOutOfRangeException(nameof(frame));
        }

        var start = Begin();
        (_shown, _source, _stepsLeft, _waiting) = (frame, PoseSource.Motion, 0, 0);
        ShowAsBefore();
        End(start);
    }

    /// <summary>The project of the last picture at the frame that is shown. An edit since then still counts as one.</summary>
    private void ShowAsBefore()
    {
        var (project, isEdited) = (Project, _isEdited);
        Project = _shownProject!;
        try
        {
            Show(_shown);
        }
        finally
        {
            (Project, _isEdited) = (project, isEdited);
        }
    }

    /// <summary>
    /// The same frame once more. Nothing is calculated unless there was an edit. When that changed the pose or the gravity, the bodies go on from where they are until they are at rest,
    /// as MMD calculates while it stands; with <see cref="PhysicsMode.Trace"/>, where it does not, they are put to the new pose. ASSUMED: that MMD does so too with that mode.
    /// </summary>
    /// <param name="seconds">Since the last picture; null while a film is held, whose bodies wait for the next frame.</param>
    /// <param name="source">As for <see cref="Jump"/>.</param>
    public void Stand(float? seconds, PoseSource source = PoseSource.Motion)
    {
        var start = Begin();
        StandStill(seconds, source);
        End(start);
    }

    private void StandStill(float? seconds, PoseSource source)
    {
        var (isNew, moves) = (_isEdited || source != _source || Late != _shownLate, false);
        if (_isEdited || source != _source)
        {
            _source = source;
            if (Mode == PhysicsMode.Trace && seconds is not null && ChangesPose())
            {
                JumpTo(_shown, source);
                return;
            }

            if (Mode is PhysicsMode.Always or PhysicsMode.PlayingOnly && ChangesPose())
            {
                // The first step comes at once: the edit is to be seen in this picture.
                (moves, _waiting, _stepsLeft) = (true, _stepsLeft > 0 ? _waiting : HalfFrame, 2 * FramesToSettle);
            }
        }

        if (_stepsLeft > 0 && seconds is { } passed)
        {
            _waiting += float.IsFinite(passed) ? Math.Clamp(passed, 0, MostSteps * HalfFrame) : 0;
            var steps = Math.Min(Math.Min((int)(_waiting / HalfFrame), MostSteps), _stepsLeft);
            steps = moves ? Math.Max(steps, 1) : steps;
            if (steps > 0)
            {
                KeepBodies(isLong: true);
            }

            if (steps > 0 && _shown == (int)_shown)
            {
                // After a film settled here the bodies are up to one frame further, and go on from there.
                _at = (int)_shown;
            }

            for (var i = 0; i < steps; i++)
            {
                Step(HalfFrame);
                _hasStood = true;
            }

            _stepsLeft -= steps;
            _waiting = Math.Clamp(_waiting - (steps * HalfFrame), 0, HalfFrame);
            if (steps > 0 && _shown == _at)
            {
                // The last step has left the models as they are to be shown.
                NoteShown();
                return;
            }

            isNew |= steps > 0;
        }

        if (isNew)
        {
            Show(_shown);
        }
    }

    /// <summary>
    /// After a picture that came to nothing: all is as after the one before it, and the project is the one of that. When nothing was shown yet all begins anew. Also when the models were posed by
    /// something else meanwhile, such as other physics for the same ones.
    /// </summary>
    internal void GoBack()
    {
        _isSpoilt = true;
        if (_isUnfinished)
        {
            (_isUnfinished, _isEdited) = (false, false);
            (_at, _shown, _first, _gravity, _source, _stepsLeft, _waiting, _hasStood) =
                (_keptNumbers.At, _keptNumbers.Shown, _keptNumbers.First, _keptNumbers.Gravity, _keptNumbers.Source, _keptNumbers.StepsLeft, _keptNumbers.Waiting, _keptNumbers.HasStood);
            if (_hasKeptBodies)
            {
                _keptRunning.CopyTo(_isRunning, 0);
                for (var i = 0; i < _models.Length; i++)
                {
                    _models[i]!.PutBack(_keptModels[i]);
                }

                _keptContacts.PutBack(_space);
                _space.SetGravity(_gravity);
            }
        }

        Project = _shownProject ?? Project;
    }

    /// <returns>When the picture was begun.</returns>
    private long Begin()
    {
        (_isUnfinished, _hasKeptBodies, _mayStop) = (true, false, Cancel.CanBeCanceled);
        _keptNumbers = new Numbers(_at, _shown, _first, _gravity, _source, _stepsLeft, _waiting, _hasStood);
        var start = Stopwatch.GetTimestamp();
        if (_isSpoilt && _shownProject is not null)
        {
            ShowAsBefore();
        }

        return start;
    }

    private void End(long start) => (_isUnfinished, _mayStop, _isSpoilt, _isSlow) = (false, false, false, Stopwatch.GetElapsedTime(start) > SlowPicture);

    /// <summary>Before anything moves the bodies.</summary>
    /// <param name="isLong">Whether it is more than a step.</param>
    private void KeepBodies(bool isLong)
    {
        // Before the first picture there is nothing to go back to.
        if (!_mayStop || _hasKeptBodies || _keptNumbers.Shown < 0 || Mode == PhysicsMode.Off)
        {
            return;
        }

        if (!isLong && !_isSlow)
        {
            _mayStop = false;
            return;
        }

        if (_keptModels.Length != _models.Length)
        {
            (_keptModels, _keptRunning) = ([.. _models.Select(_ => new ModelPhysics.Kept())], new bool[_models.Length]);
        }

        _isRunning.CopyTo(_keptRunning, 0);
        for (var i = 0; i < _models.Length; i++)
        {
            _models[i]!.Keep(_keptModels[i]);
        }

        _keptContacts.Keep(_space);
        _hasKeptBodies = true;
    }

    /// <summary>What has to go back beside the bodies.</summary>
    private readonly record struct Numbers(int At, float Shown, float First, Vector3 Gravity, PoseSource Source, int StepsLeft, float Waiting, bool HasStood);

    /// <summary>Whether the bones, morphs, switches or gravity that the project has now are others than in the last picture.</summary>
    private bool ChangesPose()
    {
        _inputs.Keep(_poses);
        // Bones that keys take out of physics start from where physics left them, as in the last picture.
        for (var i = 0; i < _poses.Length; i++)
        {
            _poses[i].PhysicsPoses = _models[i]?.Poses;
        }

        Project.Apply(_shown, _source);
        Array.ForEach(_poses, pose => pose.PhysicsPoses = null);
        return !_inputs.AreThoseOf(_poses) || GravityAt((int)_shown) != _shownGravity;
    }

    private void Settle()
    {
        if (RemembersRest && _rest.IsFor(_poses, _gravity))
        {
            for (var i = 0; i < _models.Length; i++)
            {
                _isRunning[i] = _poses[i].Visible;
                if (_isRunning[i])
                {
                    _models[i]!.PutBack(_rest.Bodies[i], _poses[i]);
                }
                else
                {
                    _models[i]!.Leave();
                }
            }

            _rest.Contacts.PutBack(_space);
            _space.SetGravity(_gravity);
            return;
        }

        _rest.Begin(_poses, _gravity);
        for (var i = 0; i < FramesToSettle; i++)
        {
            StepAll(FrameTime);
        }

        for (var i = 0; i < _models.Length; i++)
        {
            _models[i]!.Keep(ref _rest.Bodies[i]);
        }

        _rest.Contacts.Keep(_space);
        _rest.Complete();
    }

    /// <summary>Beyond this frames are no longer whole numbers; no project is so long.</summary>
    private static float Clean(float frame) => float.IsFinite(frame) ? Math.Clamp(frame, 0, 10_000_000) : 0;

    private void GoTo(float frame)
    {
        if (Mode == PhysicsMode.Off)
        {
            return;
        }

        while (_at < frame)
        {
            _at++;
            _hasStood = false;
            Step(FrameTime);
        }
    }

    /// <summary>See <see cref="PerSecond"/>. The frames of very long projects are no longer exact; then the steps still are as many in all.</summary>
    private void GoToPicture(float frame, int perSecond)
    {
        if (Mode == PhysicsMode.Off)
        {
            return;
        }

        var steps = StepsUpTo(frame) - StepsUpTo(_shown);
        foreach (var physics in _models)
        {
            physics!.GoOn();
        }

        for (var step = 1; step <= steps; step++)
        {
            var at = Math.Min(_shown + (step / 2f), frame);
            SolveBeforePhysics(at);
            _gravity = GravityAt((int)at);
            StepAll(HalfFrame, 0.5f);
        }

        if (steps == 0)
        {
            SolveBeforePhysics(frame);
            BeginOrLeave();
        }

        _at = (int)frame;
        FinishStep(frame);

        long StepsUpTo(float shown)
        {
            var picture = (long)Math.Round(((double)shown - _first) * perSecond / Scene.FrameTime.PerSecond);
            return ((60 * picture) + perSecond - 1) / perSecond;
        }
    }

    /// <summary>Lets the bodies follow the pose of the frame <see cref="_at"/>.</summary>
    private void Step(float seconds)
    {
        foreach (var physics in _models)
        {
            physics!.GoOn();
        }

        SolveBeforePhysics(_at);
        _gravity = GravityAt(_at);
        StepAll(seconds);
        FinishStep(_at);
    }

    /// <summary>The bodies have gone on to this frame; now the bones.</summary>
    private void FinishStep(float frame)
    {
        // Physics began from where the keys have the bones; what is shown hangs on the swing of the frame before.
        for (var i = 0; i < _models.Length; i++)
        {
            if (_isRunning[i])
            {
                _models[i]!.Swing.GoOn(_poses[i], Mode != PhysicsMode.Always);
            }
            else
            {
                _models[i]!.Swing.Forget();
            }
        }

        SolveBeforePhysics(frame, 1);
        Finish(1);
        for (var i = 0; i < _models.Length; i++)
        {
            if (_isRunning[i])
            {
                _models[i]!.Swing.Keep(_poses[i]);
            }
        }
    }

    private Vector3 GravityAt(int frame)
    {
        // MMD's 9.8 is 98 here, as its units are a tenth of a metre.
        var gravity = _source == PoseSource.Now ? ProjectGravity.Of(Project.Document.GravityNow) : Project.Gravity.At(frame);
        var pull = gravity.Noise is { } noise ? Noisy(frame, gravity, noise) : gravity.Direction * gravity.Strength * 10;
        return float.IsFinite(pull.LengthSquared()) ? pull : default;
    }

    /// <summary>
    /// The choice that counts at this frame, with the number that the keys had when it was made, but the direction and strength of now. ASSUMED: that these go on between two choices. What the panel says and the
    /// keys do not counts at once.
    /// </summary>
    private Vector3 Noisy(int frame, in GravityValues gravity, int noise)
    {
        var stretch = Project.Gravity.NoiseAt(frame, GravityNoise.StepsEach);
        if (_source != PoseSource.Now || Project.Gravity.At(frame).Noise == noise)
        {
            return stretch is { } chosen
                ? GravityNoise.At(gravity.Direction, gravity.Strength, Project.Gravity.At(chosen.Frame).Noise ?? noise, chosen.Step, _seed)
                : gravity.Direction * gravity.Strength * 10;
        }

        return GravityNoise.At(gravity.Direction, gravity.Strength, noise, stretch?.Step ?? ((long)frame * ProjectGravity.StepsPerFrame), _seed);
    }

    /// <param name="push">How much of the impulses of a frame.</param>
    private void StepAll(float seconds, float push = 1)
    {
        Stepping?.Invoke();
        if (_mayStop)
        {
            Cancel.ThrowIfCancellationRequested();
        }

        var start = Time is null ? 0 : Stopwatch.GetTimestamp();
        StepModels(seconds, push);
        Time?.Add(Stopwatch.GetTimestamp() - start);
    }

    private void StepModels(float seconds, float push)
    {
        BeginOrLeave();
        for (var i = 0; i < _models.Length; i++)
        {
            if (_isRunning[i])
            {
                _models[i]!.BeforeStep(Project.Models[i].Model, push);
            }
        }

        _space.Step(seconds, _gravity);
        for (var i = 0; i < _models.Length; i++)
        {
            var physics = _models[i]!;
            var told = physics.Warnings.Count;
            if (_isRunning[i])
            {
                physics.AfterStep(Project.Models[i].Model);
            }

            if (physics.Warnings.Count > told)
            {
                _warnings.Add(physics.Warnings[^1]);
            }
        }
    }

    /// <summary>A model that appears has its bodies where its bones are, and those of a hidden one stand still.</summary>
    private void BeginOrLeave()
    {
        for (var i = 0; i < _models.Length; i++)
        {
            var (physics, model) = (_models[i]!, Project.Models[i].Model);
            if (!model.Visible)
            {
                physics.Leave();
                _isRunning[i] = false;
                continue;
            }

            if (!_isRunning[i])
            {
                _isRunning[i] = true;
                physics.Reset(model);
            }
        }
    }

    /// <summary>The first half of a frame. Nothing of physics stays in the models, so that they can be solved without it at any time.</summary>
    /// <param name="swing">For what is shown: how far the time is from the whole frame before to the last one. Null for where the keys alone have the bones.</param>
    /// <param name="late">See <see cref="Late"/>. With 0 all hangs on where physics has its parent now.</param>
    /// <param name="now">For each model the swing to take instead of the remembered one; null in it for one that hangs on nothing that swings.</param>
    private void SolveBeforePhysics(float frame, float? swing = null, float late = 1, BoneSwing?[]? now = null)
    {
        SetPoses(true);
        try
        {
            Project.SolveUnlessGivenUp(frame, _source, _mayStop ? Cancel : default);
        }
        finally
        {
            SetPoses(false);
        }

        void SetPoses(bool isSolving)
        {
            for (var i = 0; i < _models.Length; i++)
            {
                _poses[i].PhysicsPoses = isSolving ? _models[i]?.Poses : null;
                (_poses[i].PhysicsMoves, _poses[i].KeysCanStopPhysics) = (isSolving && _isRunning[i] ? _models[i]?.Moves : null, Mode != PhysicsMode.Always);
                _poses[i].Swing = isSolving && MmdAssumptions.SwingsOnePictureLate && swing is { } rate && late > 0 && _isRunning[i] ? now is null ? _models[i]?.Swing.At(rate, late) : now[i] : null;
            }
        }
    }

    private void Show(float frame)
    {
        var rate = PerSecond is null ? 1 - (_at - frame) : 1;
        SolveBeforePhysics(frame, rate, Late);
        Finish(rate, isShown: true);
        NoteShown();
    }

    /// <summary>
    /// After <see cref="Jump"/> or <see cref="Play"/> to a whole frame: the bodies stay where they are, but all that hangs on them follows them at once and not one picture late, as it will when keys move them:
    /// for <see cref="SceneModel.KeyOf"/>. No later picture changes by this, but the shown one is not in the models any more: only <see cref="Jump"/> or <see cref="Play"/> to another frame brings one back.
    /// </summary>
    /// <param name="isKeyed">Which models get keys; all without it. The others go on swinging, so what hangs on them stays late.</param>
    internal void SolveWithoutDelay(Func<PlayedModel, bool>? isKeyed = null)
    {
        if (Mode == PhysicsMode.Off)
        {
            return;
        }

        // First as if nothing swung. What takes something from a swinging bone before physics, by append or as another model that hangs on it, stands wrong then, and physics is seen from there. So once more with
        // the swing that this gave, until it gives the same: a second time for nearly every project, and once more for each such bone behind another.
        _swingNow ??= [.. _poses.Select(pose => new BoneSwing(pose.Data.Bones.Length))];
        Array.ForEach(_swingNow, swing => Array.Clear(swing.To));
        var swings = new BoneSwing?[_models.Length];
        for (var i = 0; i < swings.Length; i++)
        {
            swings[i] = isKeyed?.Invoke(Project.Models[i]) == false ? _models[i]!.Swing.At(1) : null;
        }

        SolveBeforePhysics(_shown, 1, now: swings);
        Finish(1, isShown: true);
        for (var times = 0; times < MostTimesAgain && TakeSwingNow(); times++)
        {
            for (var i = 0; i < swings.Length; i++)
            {
                swings[i] = isKeyed?.Invoke(Project.Models[i]) == false ? swings[i] : _swingNow[i];
            }

            SolveBeforePhysics(_shown, 1, now: swings);
            Finish(1, isShown: true);
        }
    }

    private const int MostTimesAgain = 8;

    /// <summary>For <see cref="SolveWithoutDelay"/>: how the bones of physics stand in the frame itself.</summary>
    private BoneSwing[]? _swingNow;

    /// <returns>Whether that is anything new.</returns>
    private bool TakeSwingNow()
    {
        const float same = 1e-5f;
        var isNew = false;
        for (var i = 0; i < _poses.Length; i++)
        {
            var swing = _swingNow![i];
            swing.TakeTurns();
            Array.Clear(swing.To);
            if (_isRunning[i])
            {
                _models[i]!.Swing.Keep(_poses[i], swing.To);
            }

            for (var bone = 0; bone < swing.To.Length && !isNew; bone++)
            {
                isNew = (swing.From[bone], swing.To[bone]) switch
                {
                    (null, null) => false,
                    ({ } a, { } b) => !(Vector3.Distance(a.Move ?? default, b.Move ?? default) <= same && Math.Min((a.Turn - b.Turn).Length(), (a.Turn + b.Turn).Length()) <= same),
                    _ => true,
                };
            }
        }

        return isNew;
    }

    private void NoteShown()
    {
        (_isEdited, _shownProject, _shownGravity, _shownLate, Solved) = (false, Project, GravityAt((int)_shown), Late, Solved + 1);
        if (!_hasToldCut && Project.IsCutShort)
        {
            _hasToldCut = true;
            _warnings.Add(Notice.Of("IKの計算が多すぎるので、途中でやめたフレームがあります。そのフレームでは、足などの位置が正しくありません。",
                "There are frames whose IK was too much to calculate and was given up. In these the feet, for example, are not where they should be."));
        }
    }

    /// <summary>The second half of a frame.</summary>
    private void Finish(float rate, bool isShown = false)
    {
        for (var i = 0; i < _models.Length; i++)
        {
            if (Project.Models[i].Model is { Visible: true } model)
            {
                _models[i]?.WriteBack(model, _isRunning[i] ? rate : 1);
            }
        }

        Project.SolveAfterPhysics();
        if (!isShown && Mode is (PhysicsMode.PlayingOnly or PhysicsMode.Trace))
        {
            for (var i = 0; i < _models.Length; i++)
            {
                _models[i]!.Keep(_isRunning[i] ? Project.Models[i].Model : null);
            }
        }
    }
}

/// <summary>How long the steps of physics took in all: the bodies that follow bones, the engine, and looking whether the numbers are still sound.</summary>
public sealed class StepTime
{
    /// <summary>Of <see cref="Stopwatch"/>.</summary>
    public long Ticks { get; private set; }

    /// <summary>One for each frame of the film, with <see cref="ProjectPhysics.PerSecond"/> for each step of 1/60 second, and those in which a new begin comes to rest, unless that is remembered.</summary>
    public int Steps { get; private set; }

    internal void Add(long ticks) => (Ticks, Steps) = (Ticks + ticks, Steps + 1);
}
