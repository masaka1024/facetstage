using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>Where the pictures of a <see cref="PlayerSession"/> go. Everything here is called by its drawing thread.</summary>
internal interface IPlayerScreen : IDisposable
{
    /// <summary>
    /// Waits until another picture can be shown, but never long, and gives its size. Null when nobody can see one now, after a short wait too: the film and
    /// its sound go on meanwhile.
    /// </summary>
    Size? WaitForTurn();

    /// <param name="overlay">Marks for whoever edits, over the picture; null for none.</param>
    void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay);

    /// <summary>What was shown last did not get on the screen: there has to be another picture, also when it is the same.</summary>
    bool NeedsPicture => false;
}

/// <summary>How whoever edits sees the project while it stands still. A playing film has nothing of it. Never changed: another look is another object.</summary>
/// <param name="View">Instead of the camera of the project; null for that one. Angle of view and perspective are always those of the project.</param>
/// <param name="LookAt">The bone at which <paramref name="View"/> looks, wherever it goes: the numbers in the project of its model and of the bone in it. Null for the target in the view.</param>
/// <param name="Overlay">Called by the drawing thread for each picture that is another than the one before; null for no marks.</param>
internal sealed record StandingLook(CameraValues? View, (int Model, int Bone)? LookAt, Func<PoseState, OverlayState?>? Overlay);

/// <summary>What <see cref="PlayerSession.Picture"/> gives.</summary>
/// <param name="Files">All that the picture was made of, which must not be written over.</param>
internal sealed record PictureTaken(FacetStage.Formats.Image Image, ImmutableArray<string> Files);

internal enum Opening { Done, Failed, GivenUp }

/// <param name="Error">For the user when it failed.</param>
internal sealed record OpeningResult(Opening Outcome, string? Error = null);

/// <summary>
/// Opens projects and plays them, on a thread of its own, so that the window answers however long a picture takes. While it lives nobody else may use the <see cref="Gpu"/>.
/// All events come from the drawing thread, and <see cref="Dispose"/> waits for that one: who handles them must not wait for the thread of a window (BeginInvoke, not Invoke), or
/// both wait for ever when the window closes at that moment.
/// </summary>
internal sealed class PlayerSession : IDisposable
{
    /// <summary>When the GPU is lost once more within this time, something loses it again and again.</summary>
    private static readonly TimeSpan LossPeriod = TimeSpan.FromMinutes(1);

    /// <summary>When the window closes, a picture that has been calculated for longer is not waited for.</summary>
    private static readonly TimeSpan LongestLast = TimeSpan.FromSeconds(0.5);

    /// <summary>While Windows changes the driver there is no GPU for a few seconds.</summary>
    private const int ReopenTries = 20;

    /// <summary>So often a second is looked whether a picture that stands still has to be drawn anew, when the project does not say less.</summary>
    private const float RestingRate = 60;

    private Gpu _gpu;
    private bool _isReopened;
    private readonly FrameLimit _limit = new();
    private readonly Func<Gpu, IPlayerScreen> _openScreen;
    private readonly Func<IWaveDevice>? _device;
    private readonly Func<TimeSpan>? _clock;
    private readonly ErrorLog? _log;
    private readonly PlayMeasure? _measure;
    private readonly Thread _thread;

    /// <summary>Guards the fields below, which other threads set too.</summary>
    private readonly object _gate = new();
    private bool _isStopping;
    private Attempt? _attempt;
    private Played? _current;
    private Job? _job;
    private TaskCompletionSource<PictureTaken?>? _picture;

    private volatile bool _followsEffectFiles = true;

    /// <summary>For which project <see cref="TargetsChanged"/> was raised last.</summary>
    private Played? _toldEffects;

    /// <summary>When the picture was begun that is being calculated, as <see cref="Stopwatch.GetTimestamp"/>; 0 when none is. And how long the one before it took.</summary>
    private long _calculating;
    private TimeSpan _calculated;

    /// <summary>Somebody waits in <see cref="PoseOf"/>.</summary>
    private bool _isPoseAsked;

    /// <param name="openScreen">Called by the drawing thread, once for each GPU.</param>
    /// <param name="device">For tests: what plays a sound; normally the device of the PC.</param>
    /// <param name="clock">For tests, see <see cref="Playback"/>.</param>
    /// <param name="log">Gets the details of errors that nobody expects.</param>
    /// <param name="measure">Null, as usual, to measure nothing. With it every error ends the drawing: a measurement that was interrupted is of no use.</param>
    public PlayerSession(
        Gpu gpu, Func<Gpu, IPlayerScreen> openScreen, Func<IWaveDevice>? device = null, Func<TimeSpan>? clock = null, ErrorLog? log = null, PlayMeasure? measure = null)
    {
        (_gpu, _openScreen, _device, _clock, _log, _measure) = (gpu, openScreen, device, clock, log, measure);
        _thread = new Thread(Run) { Name = "Drawing", IsBackground = true };
        _thread.Start();
    }

    /// <summary>For effects. Only the pictures of the window know of it, not those that are written to files.</summary>
    public PictureMouse Mouse { get; } = new();

    /// <summary>After each new warning about the present project, with all of them.</summary>
    public event Action<string[]>? Warned;

    /// <summary>
    /// What is wrong with an effect, as it is found. Also of a project that is being opened and may never come. On the drawing thread as the others. Not what a film or its renderer finds: that is made
    /// from the same files, and says it itself.
    /// </summary>
    public event Action<EffectNote>? EffectNoted;

    /// <summary>
    /// The effects are others than before: the <see cref="Targets"/>, what an object gets, or whether one can be used. Also with each new project, and when one is let go of, just before
    /// <see cref="GpuLost"/> with false or <see cref="ProjectFailed"/>. When it comes, <see cref="Targets"/>, <see cref="EffectOf"/> and <see cref="AutomaticEffects"/> have the new ones; there are none
    /// without a project. On the drawing thread, which must not be made to wait. It does not come when the drawing ends, see <see cref="Ended"/>.
    /// After an edit it can come a little later than <see cref="Editor.EditEffects"/> returns, when the new ones are there already: so a fault in what listens cannot take the edit back.
    /// </summary>
    public event Action? TargetsChanged;

    /// <summary>
    /// The graphics card was lost, by a new driver or because Windows has reset it. True: it could be opened again, and the project stands stopped at the same frame. False: the
    /// project is let go of, and the next <see cref="Open"/> tries again.
    /// </summary>
    public event Action<bool>? GpuLost;

    /// <summary>There is another <see cref="Render.Gpu"/> after a loss, before the event that says so. It can be that of a slower card, see <see cref="Render.Gpu.PassedOver"/>.</summary>
    public event Action<Gpu>? Reopened;

    /// <summary>A project could not be drawn any more, for example for want of memory, and is let go of. The next <see cref="Open"/> can go well.</summary>
    public event Action<Project, Exception>? ProjectFailed;

    /// <summary>The drawing has ended by itself, with a <see cref="Failure"/>: something went wrong that no project can be let go of for.</summary>
    public event Action? Ended;

    /// <summary>A picture was given up with <see cref="GiveUpPicture"/>, and the project stands where the one before it was.</summary>
    public event Action? PictureGivenUp;

    /// <summary>The measurement is complete. The film goes on.</summary>
    public event Action? Measured;

    public Exception? Failure { get; private set; }

    /// <summary>Pictures shown so far.</summary>
    public long Shown => Interlocked.Read(ref _shown);

    /// <summary>
    /// 省エネモード: while the project stands still, a picture that would show the same as the one before is not drawn. All else goes on: what is standing there is calculated for each picture as before, so nothing that
    /// changes it has to say so. Not while a film plays, for a measurement, or for what is written into files.
    /// </summary>
    public bool SavesEnergy
    {
        get => _savesEnergy;
        set => _savesEnergy = value;
    }

    /// <summary>Just now nothing is drawn because of <see cref="SavesEnergy"/>.</summary>
    public bool IsSavingEnergy => _isSavingEnergy;

    /// <summary>For tests: how often there was a picture to show, drawn or found to be the same.</summary>
    internal long Turns => Interlocked.Read(ref _turns);

    /// <summary>The next picture is drawn, also when it shows the same: something else may have painted over it.</summary>
    public void DrawAgain() => Interlocked.Exchange(ref _isPictureAsked, 1);

    /// <summary>For tests: nobody can see the window, and the last picture that was begun before is shown.</summary>
    internal bool IsResting => Volatile.Read(ref _isResting);

    private long _shown, _turns;
    private bool _isResting;
    private volatile bool _savesEnergy, _isSavingEnergy;
    private int _isPictureAsked;

    private volatile StandingLook? _look;
    private volatile PlayOptions _options = PlayOptions.Usual;
    private volatile bool _hidesBodies;
    private int _isResetAsked, _areTexturesAsked, _areBackdropsAsked, _areEffectsAsked;

    /// <summary>From the next picture on. Null for the project as it is.</summary>
    public StandingLook? Look
    {
        get => _look;
        set => _look = value;
    }

    /// <summary>What is switched for all projects, from the next picture on. A measurement does without: it shall be the same for everybody.</summary>
    public PlayOptions Options
    {
        get => _options;
        set => _options = value;
    }

    /// <summary>剛体表示 is not drawn, though it is switched on: on the whole screen, from the next picture on.</summary>
    public bool HidesBodies
    {
        get => _hidesBodies;
        set => _hidesBodies = value;
    }

    /// <summary>See <see cref="ProjectPlayer.ResetBodies"/>. With the next picture.</summary>
    public void ResetBodies() => Interlocked.Exchange(ref _isResetAsked, 1);

    /// <summary>See <see cref="FrameRenderer.ReloadTextures"/>. With the next picture; so the next.</summary>
    public void ReloadTextures() => Interlocked.Exchange(ref _areTexturesAsked, 1);

    /// <summary>See <see cref="FrameRenderer.ReloadBackdrops"/>.</summary>
    public void ReloadBackdrops() => Interlocked.Exchange(ref _areBackdropsAsked, 1);

    /// <summary>See <see cref="FrameRenderer.UpdateEffects"/>.</summary>
    public void UpdateEffects() => Interlocked.Exchange(ref _areEffectsAsked, 1);

    /// <summary>自動更新, see <see cref="FrameRenderer.FollowsFiles"/>. From the next picture on.</summary>
    public bool FollowsEffectFiles
    {
        get => _followsEffectFiles;
        set => _followsEffectFiles = value;
    }

    /// <summary>Milliseconds between two tries to open a GPU again. Tests do not want to wait so long.</summary>
    internal int ReopenPause { get; init; } = 500;

    /// <summary>See <see cref="FilmExporter.KeepsAwake"/>.</summary>
    internal Func<IDisposable> KeepsAwake { get; set; } = static () => new KeepAwake();

    /// <summary>For tests, see <see cref="FilmExporter.Drawing"/>.</summary>
    internal Action<int, FrameState>? DrawingFilm { get; set; }

    /// <summary>For tests, see <see cref="ProjectPlayer.Stepping"/>. Of the projects that are opened from then on.</summary>
    internal Action? Stepping { get; set; }

    /// <summary>For tests, see <see cref="BackdropFilms.Reading"/>.</summary>
    internal Action<int>? ReadingBackdrop { get; init; }

    /// <summary>The full paths of the effects that the last picture should have and could not use. See <see cref="FrameRenderer.UnusableEffects"/>.</summary>
    public ImmutableArray<string> UnusableEffects
    {
        get
        {
            lock (_gate)
            {
                return _current?.UnusableEffects ?? [];
            }
        }
    }

    /// <summary>The offscreen targets that the effects of the last picture have. The main screen, <see cref="EmmTab.MainName"/>, is not among them.</summary>
    public ImmutableArray<OffscreenTab> Targets => Effects?.Targets ?? [];

    /// <summary>
    /// What an object has in a tab, as the last picture of the present project had it: from the .emm, or what it gets by itself. A null when there is no such tab, object or material, or no project.
    /// </summary>
    /// <param name="tab"><see cref="EmmTab.MainName"/> or the name of one of the <see cref="Targets"/>.</param>
    /// <param name="id">By the number that it has as all are drawn, such as "Pmd2", see <see cref="Edit.EffectEdits"/>; on the main screen also <see cref="EmmTab.DefaultId"/>.</param>
    /// <param name="material">From 0; null for the whole object.</param>
    public EffectInUse? EffectOf(string tab, string id, int? material) => Effects?.Of(tab, id, material);

    /// <summary>What the objects get by themselves, for the <see cref="Edit.EffectEdits"/>; null before the first picture.</summary>
    public AutomaticEffects? AutomaticEffects => Effects?.Automatic;

    /// <summary>All of these as one, so that nothing changes in between; null before the first picture and without a project.</summary>
    public EffectsInUse? Effects
    {
        get
        {
            lock (_gate)
            {
                return _current?.Effects;
            }
        }
    }

    /// <summary>How large the film or the picture is that the last picture of the present project has behind it; null when it has none.</summary>
    public BackdropSize? BackdropSizeOf(bool isFilm)
    {
        lock (_gate)
        {
            return isFilm ? _current?.FilmSize : _current?.PictureSize;
        }
    }

    /// <summary>Another one after the first was lost; this object then releases it.</summary>
    internal Gpu Gpu => _gpu;

    /// <summary>The present project, with those edits that a picture has had already; null before the first.</summary>
    public Project? Project
    {
        get
        {
            lock (_gate)
            {
                return _current?.Project;
            }
        }
    }

    /// <summary>To play, stop and seek it. A new one with each project.</summary>
    public Playback? Playback
    {
        get
        {
            lock (_gate)
            {
                return _current?.Playback;
            }
        }
    }

    /// <summary>What the last picture of the present project showed; null before its first. For the threads that edit: it is a copy, which says itself of which project it is.</summary>
    public PoseState? Pose
    {
        get
        {
            Played? current;
            lock (_gate)
            {
                current = _current;
            }

            return current?.Poses.Pose;
        }
    }

    /// <summary>
    /// How just this project stands at its <see cref="PmmSettings.CurrentFrame"/>. Other than <see cref="Pose"/> never that of a picture from before an edit or of a playing film. When there was
    /// none yet it waits for the next picture, or for what that would show when nobody can see the window.
    /// </summary>
    /// <param name="document">Given to <see cref="Use"/> before.</param>
    /// <param name="patience">For at most so long; zero for only what is there.</param>
    /// <returns>Null when it does not come in that time, or cannot come: the film plays or stands elsewhere, or there is no such project here any more.</returns>
    public PoseState? PoseOf(PmmDocument document, TimeSpan patience)
    {
        var begin = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            while (!_isStopping && _current is { } current && current.Project.Document.IsOfSameProject(document))
            {
                if (current.PoseOf(document) is { } pose)
                {
                    return pose;
                }

                if (ReferenceEquals(current.GivenUp, document))
                {
                    return null;
                }

                var left = patience - Stopwatch.GetElapsedTime(begin);
                if (left <= TimeSpan.Zero || current.Playback.IsPlaying || (int)current.Playback.Frame != document.Settings.CurrentFrame)
                {
                    return null;
                }

                _isPoseAsked = true;
                Monitor.Wait(_gate, left);
            }

            return null;
        }
    }

    /// <summary>
    /// The present project after an edit. Does not wait: the drawing thread takes it before the next picture, and of several only the newest. Effects, sound and the playing film go on.
    /// <para>
    /// From the first call on, a project that stands still at its <see cref="PmmSettings.CurrentFrame"/> shows its values of now, and at all other times its motion. So to go to another
    /// frame this and <see cref="Playback.Seek"/> can come in any order. Whoever wants that from the opening on begins with <see cref="NowValues.WhenOpened"/>.
    /// </para>
    /// </summary>
    /// <param name="document">Made from the <see cref="Project"/>'s. One of a project that has been replaced or let go of meanwhile is left out: whoever edits may not know it yet.</param>
    /// <exception cref="ArgumentException">It is of the present project, but with other models or accessories: these have to be loaded first.</exception>
    public void Use(PmmDocument document) => Use(document, (_, _) => true, null);

    /// <summary>The same for whoever edits the effects too: these are the ones that <see cref="Has(PmmDocument, EmmData?)"/> has said yes to.</summary>
    public void Use(PmmDocument document, EmmData? effects) => Use(document, AreSame, effects);

    private static bool AreSame(EmmData? a, EmmData? b) => ReferenceEquals(a, b) || (a is not null && b is not null && Edit.EffectEdits.AreSame(a, b));

    private void Use(PmmDocument document, Func<EmmData?, EmmData?, bool> areSame, EmmData? effects)
    {
        lock (_gate)
        {
            if (_isStopping || _current is not { } current || !current.Project.Document.IsOfSameProject(document))
            {
                return;
            }

            if (current.Loading is { } loading && Project.HaveSameFiles(document, loading.Document) && areSame(effects, loading.Effects))
            {
                loading.Document = document;
                return;
            }

            if (!Project.HaveSameFiles(document, current.Files))
            {
                throw new ArgumentException("The project has other models or accessories.", nameof(document));
            }

            // Undo was quicker than the files.
            current.GiveUpLoading();
            (current.Wanted, current.GivenUp) = (document, null);
        }
    }

    /// <summary>
    /// The present project with other models, accessories, effects or another sound than it has, which <see cref="Use"/> does not take. The files are read on a thread of their own, and all joins the
    /// picture at once when everything is there. Until then, and when it fails, the project is played as it was. What stays keeps all that it has gathered; physics begins anew.
    /// <para>Of several calls only the newest counts. An edit that comes meanwhile goes with it, or, when it has the models of the present project, ends it.</para>
    /// </summary>
    /// <param name="document">As with <see cref="Use"/>.</param>
    /// <param name="effects">What the .emm would say now; null for none.</param>
    /// <returns>When it is shown, or nobody can see it now: null. For the user why not, when it failed. Null also when something newer has come, or the project has gone.</returns>
    public Task<string?> LoadFiles(PmmDocument document, EmmData? effects)
    {
        FilesOnTheirWay files;
        Played present;
        lock (_gate)
        {
            if (_isStopping || _current is not { } current || !current.Project.Document.IsOfSameProject(document))
            {
                return Task.FromResult<string?>(null);
            }

            current.GiveUpLoading();
            (present, current.Loading) = (current, files = new FilesOnTheirWay(document, effects, _log));
        }

        Task.Run(() => Read(files, present));
        return files.Result;
    }

    /// <summary>All files of a project on its way are read, and it comes with the next picture.</summary>
    internal bool IsNextRead
    {
        get
        {
            lock (_gate)
            {
                return _attempt?.Player is not null;
            }
        }
    }

    /// <summary>Whether <see cref="Use"/> takes it, or would when the files are there that are on their way. Also when it is of a project that has gone, which that leaves out.</summary>
    public bool Has(PmmDocument document) => Has(document, (_, _) => true, null);

    /// <summary>The same with these effects.</summary>
    public bool Has(PmmDocument document, EmmData? effects) => Has(document, AreSame, effects);

    private bool Has(PmmDocument document, Func<EmmData?, EmmData?, bool> areSame, EmmData? effects)
    {
        lock (_gate)
        {
            return _isStopping || _current is not { } current || !current.Project.Document.IsOfSameProject(document)
                || (current.Loading is { } loading && Project.HaveSameFiles(document, loading.Document) && areSame(effects, loading.Effects))
                || (Project.HaveSameFiles(document, current.Files) && areSame(effects, current.FilesEffects));
        }
    }

    private void Read(FilesOnTheirWay files, Played present)
    {
        try
        {
            var project = present.Project.ReadFor(files.Document, files.Effects, files.Cancel);

            // What could not be shown before stays so, as when a project is opened. But nobody adds an accessory to see nothing of it.
            var missing = project.Document.Accessories.Where((a, i) => !project.Accessories.Any(shown => shown.Index == i)).FirstOrDefault(a => !present.Knows(a));
            lock (_gate)
            {
                if (present.Loading != files)
                {
                    return;
                }

                if (missing is null)
                {
                    files.Project = project;
                    return;
                }

                present.Loading = null;
            }

            files.Fail(project.Warnings.FirstOrDefault(w => w.Contains(missing.File, StringComparison.Ordinal)) ?? missing.File);
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                present.Loading = present.Loading == files ? null : present.Loading;
            }

            files.End(error);
        }
    }

    /// <summary>
    /// Opens a project in place of the present one, as soon as everything of it is there: its files, its effects and its first picture. Until then, and when that fails or is given
    /// up, the present one stays as it is and goes on playing; only while the effects of the new one are converted it stands still, and is silent.
    /// The new one stands at its first frame. A second call gives up the first.
    /// </summary>
    /// <param name="mmdFolder">The folder of MikuMikuDance.exe.</param>
    public Task<OpeningResult> Open(string pmm, string mmdFolder) => Open(() => ProjectFile.Open(Path.GetFullPath(pmm), mmdFolder));

    /// <summary>The same for a project that comes from somewhere else.</summary>
    /// <param name="load">Reads it, on a thread of its own.</param>
    public Task<OpeningResult> Open(Func<Project> load)
    {
        var attempt = new Attempt(_log);
        lock (_gate)
        {
            if (_isStopping)
            {
                attempt.End(Opening.GivenUp);
                return attempt.Result;
            }

            _attempt?.GiveUp();
            _attempt = attempt;
        }

        Task.Run(() => Load(attempt, load));
        return attempt.Result;
    }

    /// <summary>
    /// Writes the present project into a film, with the edits that were given to <see cref="Use"/> before. The drawing thread does it, so the window shows no new picture until it is done, and the present renderer is let go
    /// of to make room. Afterwards the project stands still at the frame at which it stood or played before. <see cref="Dispose"/> ends the film as <paramref name="cancel"/> does.
    /// </summary>
    /// <param name="open">As the others see <see cref="FilmExporter.Run"/>.</param>
    /// <param name="progress">Called on the drawing thread: as with the events, it must not wait for that of a window.</param>
    /// <returns>When the film has ended. An error that nobody expects comes out of the task, and the session goes on.</returns>
    public Task<FilmResult> Export(FilmPlan plan, Func<string, IFilmWriter> open, string file, Action<FilmProgress> progress, CancellationToken cancel, bool? replaces = null)
    {
        lock (_gate)
        {
            if (_isStopping)
            {
                return Task.FromResult(new FilmResult(FilmEnd.Cancelled, 0, null, null));
            }

            if (_current is null)
            {
                return Task.FromResult(new FilmResult(FilmEnd.Failed, 0, null, Texts.FilmWithoutProject));
            }

            if (_job is not null)
            {
                throw new InvalidOperationException("A film is being written.");
            }

            _job = new Job(plan, open, file, progress, cancel, replaces);
            return _job.Result;
        }
    }

    /// <summary>
    /// The frame at which the present project stands, with the edits that were given to <see cref="Use"/> before, also those that are in no key. In the size of the project and seen by its camera, whatever
    /// the window shows; with its axes when it has them, and without any marks. The drawing thread does it between two pictures.
    /// </summary>
    /// <returns>Null when the project has gone. An error comes out of the task, and the session goes on.</returns>
    public Task<PictureTaken?> Picture()
    {
        lock (_gate)
        {
            if (_isStopping || _current is null)
            {
                return Task.FromResult<PictureTaken?>(null);
            }

            // Whoever asks while another one waits gets the same.
            _picture ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _picture.Task;
        }
    }

    /// <summary>The project that is being opened, if there is one, is not wanted any more.</summary>
    /// <returns>False when there is none, or not any more: then the result of the last call of <see cref="Open(Func{Project})"/> is there, or comes in a moment.</returns>
    public bool GiveUpOpening()
    {
        lock (_gate)
        {
            var isOpening = _attempt is not null;
            _attempt?.GiveUp();
            _attempt = null;
            return isOpening;
        }
    }

    /// <summary>
    /// What <see cref="LoadFiles"/> is bringing is not wanted any more. Before the next file, the next step of physics or the next shader the present project is as it was, also where its bodies are.
    /// </summary>
    /// <returns>False when there is nothing, or not any more: then the picture has it, or will in a moment.</returns>
    public bool GiveUpLoading()
    {
        lock (_gate)
        {
            if (_current is { Loading: not null } current)
            {
                current.GiveUpLoading();
                return true;
            }

            return _current?.GiveUpTrial() == true;
        }
    }

    /// <summary>
    /// The user does not want to wait for the picture that is being calculated: the film stops, and the project stands where the last picture was, with all as it was then. An edit that came with the
    /// picture stays in the document, and comes with the next one. Takes until the next step of physics, or the next model.
    /// </summary>
    /// <returns>False when there is nothing to give up.</returns>
    public bool GiveUpPicture()
    {
        lock (_gate)
        {
            if (_current is not { } current)
            {
                return false;
            }

            if (_calculating != 0)
            {
                current.GiveUpCalculation();
                return true;
            }

            // Between two slow ones of a film.
            var isPlaying = current.Playback.IsPlaying;
            if (isPlaying)
            {
                current.Playback.Halt();
            }

            return isPlaying;
        }
    }

    /// <summary>
    /// Whether the picture that is being calculated, or the last one that was, takes longer than this. Not what is done for files on their way in, nor drawing and the conversion of effects.
    /// </summary>
    public bool IsSlow(TimeSpan limit)
    {
        lock (_gate)
        {
            return _calculated > limit || (_calculating != 0 && Stopwatch.GetElapsedTime(_calculating) > limit);
        }
    }

    /// <summary>
    /// Silences the sound at once, ends the conversion of effects with the programs that do it, and waits for the picture that is being drawn. Reading the files of a project that is
    /// being opened is not waited for: it uses nothing of this object.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _isStopping = true;
            _attempt?.GiveUp();
            _attempt = null;
            _current?.Silence();
            _current?.GiveUpTrial();
            if (_calculating != 0 && Stopwatch.GetElapsedTime(_calculating) > LongestLast)
            {
                _current?.GiveUpCalculation();
            }

            _job?.Cancel();
            Monitor.PulseAll(_gate);
        }

        _thread.Join();
        if (_isReopened)
        {
            _gpu.Dispose();
        }
    }

    private void Load(Attempt attempt, Func<Project> load)
    {
        try
        {
            var player = new ProjectPlayer(load()) { Cancel = attempt.Cancel, Stepping = Stepping, FollowsFrameRate = true };
            lock (_gate)
            {
                attempt.Player = player;
                _current?.Hurry();
                Monitor.PulseAll(_gate);
            }
        }
        catch (Exception error)
        {
            attempt.End(error);
        }
    }

    private void Run()
    {
        try
        {
            DrawAlsoAfterLoss();
        }
        catch (OperationCanceledException) when (_isStopping)
        {
            // An effect was saved while its project was playing, and the conversion is not wanted any more.
        }
        catch (Exception error)
        {
            Failure = error;
        }

        Played? last;
        lock (_gate)
        {
            _isStopping = true;
            _attempt?.GiveUp();
            _attempt = null;
            (last, _current) = (_current, null);
            EndJob();
        }

        try
        {
            last?.Dispose();
        }
        catch (Exception error)
        {
            Failure ??= error;
        }

        _limit.Dispose();
        if (Failure is not null)
        {
            Ended?.Invoke();
        }
    }

    /// <summary>
    /// When the GPU is lost, everything that belongs to it is made anew, once. When it is lost again, or cannot be opened, the user decides what comes next. So he does after any
    /// other error of a project, which would come back with the next picture.
    /// </summary>
    private void DrawAlsoAfterLoss()
    {
        long? lost = null;
        var isReopened = false;
        while (true)
        {
            try
            {
                using var screen = _openScreen(_gpu);
                if (isReopened)
                {
                    isReopened = false;
                    _current?.CreateRenderer(_gpu);
                    GpuLost?.Invoke(true);
                }

                Draw(screen);
                return;
            }
            catch (GpuException error) when (error.Problem == GpuProblem.DeviceLost && _measure is null)
            {
                _current?.ReleaseRenderer(_gate);
            }
            catch (Exception error) when (_current is { } failed && !_isStopping && _measure is null)
            {
                LetGo();
                ProjectFailed?.Invoke(failed.Project, error);
                continue;
            }

            // Only here has the screen released all that it had.
            var isOften = lost is { } time && Stopwatch.GetElapsedTime(time) < LossPeriod;
            lost = Stopwatch.GetTimestamp();
            if (!isOften && Reopen(ReopenTries) is null)
            {
                isReopened = true;
                continue;
            }

            LetGo();
            GpuLost?.Invoke(false);
            if (!ReopenForTheNext())
            {
                return;
            }

            lost = null;
        }
    }

    private PlayOptions OptionsNow => _measure is null ? _options : PlayOptions.Usual;

    private void LetGo()
    {
        _isSavingEnergy = false;
        Played? gone;
        lock (_gate)
        {
            (gone, _current) = (_current, null);
            EndJob();
        }

        gone?.Dispose();
        if (gone is not null)
        {
            TargetsChanged?.Invoke();
        }
    }

    /// <summary>Under the gate: the project has gone before the film or the picture was begun.</summary>
    private void EndJob()
    {
        _job?.End(new FilmResult(FilmEnd.Cancelled, 0, null, null));
        _job?.Dispose();
        _picture?.TrySetResult(null);
        (_job, _picture) = (null, null);
    }

    /// <summary>Writes the film that somebody wants, if all edits and files are in the project.</summary>
    /// <returns>Whether the renderer is another one now.</returns>
    private bool WriteFilm(Played current)
    {
        Job job;
        lock (_gate)
        {
            if (_job is not { } wanted || !current.IsComplete)
            {
                return false;
            }

            job = wanted;
        }

        _isSavingEnergy = false;
        current.ReleaseRenderer(_gate);
        FilmResult? result = null;
        Exception? failure = null;
        try
        {
            result = new FilmExporter { KeepsAwake = KeepsAwake, Drawing = DrawingFilm }.Run(_gpu, current.Project, OptionsNow, job.Plan, job.Open, job.File, job.Progress, job.Token, job.Replaces);
        }
        catch (Exception error)
        {
            failure = error;
        }

        // Whoever hears of the end may want the next film at once.
        lock (_gate)
        {
            _job = null;
            job.Dispose();
        }

        if (result is not null)
        {
            job.End(result);
        }
        else
        {
            job.End(failure!);
        }

        // When the graphics card was lost this says so, as at any other time.
        current.CreateRenderer(_gpu);
        current.ShowAnew();
        return true;
    }

    /// <summary>Draws the picture that somebody wants, if all edits and files are in the project.</summary>
    private void TakePicture(Played current)
    {
        TaskCompletionSource<PictureTaken?> picture;
        lock (_gate)
        {
            if (_picture is not { } wanted || !current.IsComplete)
            {
                return;
            }

            (picture, _picture) = (wanted, null);
        }

        try
        {
            picture.SetResult(current.Take(_gpu));
        }
        catch (Exception error)
        {
            picture.SetException(error);
            if (error is GpuException { Problem: GpuProblem.DeviceLost })
            {
                throw;
            }

            // It has stopped in the middle, for example for want of memory. In the size of the window all can be well.
            current.RenewRenderer(_gpu);
        }
    }

    /// <returns>False when it is time to stop.</returns>
    private bool ReopenForTheNext()
    {
        while (WaitForWork(out var ready))
        {
            if (Reopen(1) is not { } error)
            {
                return true;
            }

            End(ready!, error);
        }

        return false;
    }

    /// <summary>Also returns when it is time to stop.</summary>
    /// <returns>Why there is no GPU; null when there is one.</returns>
    private GpuException? Reopen(int tries)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                _gpu = _gpu.Reopen(mayBeAnother: i == tries);
                _isReopened = true;
                Reopened?.Invoke(_gpu);
                return null;
            }
            catch (GpuException error) when (i == tries || !Pause(ReopenPause))
            {
                return error;
            }
            catch (GpuException)
            {
                // Perhaps it is there now.
            }
        }
    }

    /// <returns>False when it is time to stop.</returns>
    private bool Pause(int milliseconds)
    {
        var end = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * milliseconds / 1000);
        lock (_gate)
        {
            while (!_isStopping && Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), end) is { Ticks: > 0 } left)
            {
                Monitor.Wait(_gate, left);
            }

            return !_isStopping;
        }
    }

    /// <summary>Waits until there is something to draw.</summary>
    /// <param name="ready">A project whose files are all read.</param>
    /// <returns>False when it is time to stop.</returns>
    private bool WaitForWork(out Attempt? ready)
    {
        lock (_gate)
        {
            while (!_isStopping && _current is null && _attempt?.Player is null)
            {
                Monitor.Wait(_gate);
            }

            ready = _attempt?.Player is null ? null : _attempt;
            return !_isStopping;
        }
    }

    private void Draw(IPlayerScreen screen)
    {
        Size? size = null;
        var isBack = true;
        while (WaitForWork(out var ready))
        {
            if (ready is not null)
            {
                _isSavingEnergy = false;
                Exchange(ready, size);
            }

            if (_current is not { } current)
            {
                continue;
            }

            try
            {
                var wanted = screen.WaitForTurn();
                Volatile.Write(ref _isResting, wanted is null);
                isBack |= wanted is null;
                _measure?.Lap(PlayPart.Display);
                if (wanted is not null && _measure?.WaitsForDisplay != false)
                {
                    // Without a picture nothing else would hold this thread up.
                    var rate = current.Project.Document.Settings.FrameRate;
                    _limit.Wait(_isSavingEnergy && rate is not (>= 1 and < RestingRate) ? RestingRate : rate);
                    _measure?.Lap(PlayPart.Limit);
                }

                PmmDocument? edited;
                FilesOnTheirWay? files;
                bool isPoseAsked;
                lock (_gate)
                {
                    files = current.TakeLoaded();
                    if (_job is not null || _picture is not null)
                    {
                        // A film or a file is to have all edits, however long it takes.
                        (current.Wanted, current.GivenUp) = (current.Wanted ?? current.GivenUp, null);
                    }

                    (edited, current.Wanted) = (current.Wanted, null);
                    (isPoseAsked, _isPoseAsked) = (_isPoseAsked, false);
                }

                if (files is not null)
                {
                    current.Try(files);
                }
                else if (edited is not null)
                {
                    current.Use(edited);
                }

                if (WriteFilm(current))
                {
                    continue;
                }

                current.Options = OptionsNow;
                current.Renderer.FollowsFiles = _followsEffectFiles;
                TakePicture(current);
                if (Interlocked.Exchange(ref _isResetAsked, 0) != 0)
                {
                    current.ResetBodies();
                }

                if (Interlocked.Exchange(ref _areTexturesAsked, 0) != 0)
                {
                    current.Renderer.ReloadTextures();
                }

                if (Interlocked.Exchange(ref _areBackdropsAsked, 0) != 0)
                {
                    current.Renderer.ReloadBackdrops();
                }

                if (Interlocked.Exchange(ref _areEffectsAsked, 0) != 0)
                {
                    current.Renderer.UpdateEffects();
                }

                var look = _look;
                var isGivenUp = !Calculate(current, wanted, look, isPoseAsked, out var next);
                _measure?.Lap(PlayPart.Motion);
                if (next is { } calculated)
                {
                    current.KeepPose(calculated);
                }

                if (isPoseAsked)
                {
                    lock (_gate)
                    {
                        Monitor.PulseAll(_gate);
                    }
                }

                if (isGivenUp)
                {
                    PictureGivenUp?.Invoke();
                    continue;
                }

                if (wanted is not null && next is { } state)
                {
                    size = wanted;
                    state.Mouse = Mouse.Next(state.Clock?.Time ?? state.Time);
                    var overlay = current.OverlayFor(look);
                    if (OptionsNow.ShowsBodies && !_hidesBodies)
                    {
                        overlay = (overlay ?? new OverlayState([])) with { Bodies = current.Bodies() };
                    }

                    _isSavingEnergy = MayRest(current, screen, isBack) && current.IsStill(state, overlay);
                    if (_isSavingEnergy)
                    {
                        // Nobody else would notice.
                        _gpu.CheckDevice();
                    }
                    else
                    {
                        current.BeginPicture();
                        screen.Show(current.Renderer, state, overlay);
                        Interlocked.Increment(ref _shown);
                    }

                    isBack = false;
                    Interlocked.Increment(ref _turns);
                }
                else if (current.IsTrying)
                {
                    current.Prove(size);
                }

                var hasOtherEffects = current.NoteFiles(_gate);
                current.Keep(_gate);
                current.TellMissing();
                if (hasOtherEffects || _toldEffects != current)
                {
                    _toldEffects = current;
                    TargetsChanged?.Invoke();
                }

                if (wanted is not null && next is not null)
                {
                    current.TellWarnings(Warned);
                }

                if (_measure?.Count(next is not null, current.Point, current.Heard) == true)
                {
                    Measured?.Invoke();
                }
            }
            catch (Exception error) when (current.IsTrying && !_isStopping && error is not GpuException { Problem: GpuProblem.DeviceLost })
            {
                current.GoBack(_gate, _gpu, error);
            }
        }
    }

    /// <param name="isBack">The window is seen again, or for the first time.</param>
    private bool MayRest(Played current, IPlayerScreen screen, bool isBack)
    {
        var isAsked = Interlocked.Exchange(ref _isPictureAsked, 0) != 0;
        return _savesEnergy && _measure is null && !isAsked && !isBack && !screen.NeedsPicture && !current.Point.IsPlaying && !current.IsTrying;
    }

    /// <summary>
    /// What the last picture shows that has been calculated; null when there is none. Not a picture of something that waits for its own frame: <see cref="Use(PmmDocument)"/> and <see cref="Playback.Seek"/> are two
    /// calls, and between them a picture shows neither what was nor what is to come.
    /// </summary>
    public PmmDocument? SeenDocument
    {
        get
        {
            lock (_gate)
            {
                return _current?.SeenDocument;
            }
        }
    }

    /// <summary>There is something in the project that no picture has yet: it is on its way, or its picture was given up and it comes with the next one.</summary>
    public bool OwesPicture
    {
        get
        {
            lock (_gate)
            {
                return _current is { } current && (current.GivenUp ?? current.Wanted) is not null;
            }
        }
    }

    /// <summary>What to show next; see <see cref="Played.Next"/>.</summary>
    /// <returns>False when the user did not want to wait for it. Then the project is where it was before.</returns>
    private bool Calculate(Played current, Size? wanted, StandingLook? look, bool isPoseAsked, out FrameState? next)
    {
        if (current.IsTrying)
        {
            // That is given up as a whole.
            lock (_gate)
            {
                _calculated = default;
            }

            next = current.Next(wanted, look, isPoseAsked);
            return true;
        }

        var start = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            _calculating = start;
        }

        var isDone = false;
        next = null;
        try
        {
            next = current.Next(wanted, look, isPoseAsked);
            isDone = true;
        }
        catch (OperationCanceledException) when (!_isStopping && current.IsCalculationGivenUp)
        {
        }
        finally
        {
            lock (_gate)
            {
                (_calculating, _calculated) = (0, isDone ? Stopwatch.GetElapsedTime(start) : default);
            }
        }

        if (!isDone)
        {
            current.GoBackToLast(_gate);
        }
        else if (!_isStopping && current.IsCalculationGivenUp)
        {
            // It was there before anybody could stop it, and is shown. But the film stops.
            current.Playback.HaltWhatPlayed(current.AskedThen);
            current.ListenAgain(_gate);
            PictureGivenUp?.Invoke();
        }

        return isDone;
    }

    /// <summary>Prepares everything of the new project that needs the GPU, and only then lets go of the old one.</summary>
    private void Exchange(Attempt attempt, Size? size)
    {
        // Nobody shall hear the present one while its picture stands still.
        var present = _current?.Playback;
        present?.Hold();
        Played? next = null;
        try
        {
            next = new Played(_gpu, attempt, _device, _clock, () => Volatile.Read(ref _attempt) is { Player: not null } other && other != attempt, ReadingBackdrop, note => EffectNoted?.Invoke(note));
            (next.PhysicsTime, next.Options) = (_measure?.Physics, OptionsNow);
            next.Prepare(size);
        }
        catch (Exception error)
        {
            next?.Dispose();
            present?.Release();
            End(attempt, error);
            if (error is GpuException { Problem: GpuProblem.DeviceLost })
            {
                throw;
            }

            return;
        }

        Played? unused;
        lock (_gate)
        {
            if (_attempt == attempt)
            {
                _attempt = null;
                _current?.GiveUpLoading();
                (unused, _current) = (_current, next);
                next.ListenAgain(_gate);
                EndJob();
            }
            else
            {
                // It was given up in the last moment.
                unused = next;
            }
        }

        try
        {
            unused?.Dispose();
        }
        finally
        {
            if (unused == next)
            {
                present?.Release();
            }

            // Somebody waits for it, whatever goes wrong.
            attempt.End(unused == next ? Opening.GivenUp : Opening.Done);
        }
    }

    private void End(Attempt attempt, Exception error)
    {
        lock (_gate)
        {
            _attempt = _attempt == attempt ? null : _attempt;
        }

        attempt.End(error);
    }

    /// <summary>A film that somebody wants, see <see cref="Export"/>.</summary>
    private sealed class Job(FilmPlan plan, Func<string, IFilmWriter> open, string file, Action<FilmProgress> progress, CancellationToken cancel, bool? replaces) : IDisposable
    {
        private readonly TaskCompletionSource<FilmResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancel);

        public FilmPlan Plan => plan;

        public Func<string, IFilmWriter> Open => open;

        public string File => file;

        public bool? Replaces => replaces;

        public Action<FilmProgress> Progress => progress;

        public CancellationToken Token => _cancel.Token;

        public Task<FilmResult> Result => _result.Task;

        /// <summary>Under the gate of the session, as long as it has not ended.</summary>
        public void Cancel() => _cancel.Cancel();

        /// <summary>Under the gate as well. Lets go of what would cancel it.</summary>
        public void Dispose() => _cancel.Dispose();

        public void End(FilmResult result) => _result.TrySetResult(result);

        public void End(Exception error) => _result.TrySetException(error);
    }

    /// <summary>A project on its way in.</summary>
    private sealed class Attempt(ErrorLog? log)
    {
        private readonly TaskCompletionSource<OpeningResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _cancel = new();

        /// <summary>Set when all its files are read.</summary>
        public ProjectPlayer? Player { get; set; }

        /// <summary>Also for as long as the project is played: its effects can be saved and converted anew.</summary>
        public CancellationToken Cancel => _cancel.Token;

        public Task<OpeningResult> Result => _result.Task;

        public void GiveUp()
        {
            _cancel.Cancel();
            End(Opening.GivenUp);
        }

        public void End(Opening outcome) => _result.TrySetResult(new OpeningResult(outcome));

        /// <summary>What nobody expects goes to whoever waits for the result.</summary>
        public void End(Exception error)
        {
            if (error is OperationCanceledException)
            {
                End(Opening.GivenUp);
            }
            else if (Program.IsExpected(error))
            {
                _result.TrySetResult(new OpeningResult(Opening.Failed, ErrorText.InWindow(error, log)));
            }
            else
            {
                _result.TrySetException(error);
            }
        }

        public void CancelWork() => _cancel.Cancel();
    }

    /// <summary>The present project with other files, see <see cref="LoadFiles"/>.</summary>
    private sealed class FilesOnTheirWay(PmmDocument document, EmmData? effects, ErrorLog? log)
    {
        private readonly TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _cancel = new();

        /// <summary>For whoever reads them: nobody waits any more.</summary>
        public CancellationToken Cancel => _cancel.Token;

        /// <summary>With the edits that have come since. Guarded by the gate of the session, as the next.</summary>
        public PmmDocument Document { get; set; } = document;

        /// <summary>Set when all is read.</summary>
        public Project? Project { get; set; }

        public EmmData? Effects => effects;

        public Task<string?> Result => _result.Task;

        public void End()
        {
            _result.TrySetResult(null);
            _cancel.Cancel();
        }

        public void Fail(string reason) => _result.TrySetResult(reason);

        /// <summary>Of what nobody expects the details go to the log.</summary>
        public void End(Exception error)
        {
            if (error is OperationCanceledException)
            {
                End();
            }
            else
            {
                Fail(ErrorText.InWindow(error, log));
            }
        }
    }

    /// <summary>A project with everything that draws and plays it.</summary>
    private sealed class Played : IDisposable
    {
        private readonly Attempt _attempt;
        private readonly ProjectPlayer _player;
        private readonly Func<IWaveDevice>? _device;
        private SoundOutput? _sound;

        /// <summary>What <see cref="LoadFiles"/> has brought, until a picture was drawn with it, and the project before, with the place of the player.</summary>
        private (FilesOnTheirWay Files, Project Before, bool WasEdited, ProjectPlayer.Place Place)? _trial;

        /// <summary>And <see cref="_last"/> and <see cref="_seen"/> before.</summary>
        private ((PlayPoint Point, bool IsEdited, ProjectPlayer.Place Place)? Last, PmmDocument? Seen) _lastBefore;

        /// <summary>Whether that can still be given up. Guarded by the gate of the session, as the next two.</summary>
        private bool _isTrialOpen;

        /// <summary>End what calculates, and what draws. The second belongs to the renderer, and also ends with the project.</summary>
        private CancellationTokenSource _calculation, _drawing;

        /// <summary>Whether <see cref="Next"/> has begun and not ended.</summary>
        private volatile bool _isCalculating;

        /// <summary>What <see cref="Next"/> has given last, with the place of the player after it.</summary>
        private (PlayPoint Point, bool IsEdited, ProjectPlayer.Place Place)? _last;
        private PmmDocument? _seen;

        /// <summary>What was <see cref="Wanted"/> and <see cref="GivenUp"/> when the files came: when these go again, it is still to come. Guarded as they are.</summary>
        private (PmmDocument? Wanted, PmmDocument? GivenUp) _left;

        /// <summary>All accessories that this project ever had, shown or not.</summary>
        private readonly HashSet<(int Number, string File)> _accessories = [];
        private int _begins;
        private bool _isEdited;

        /// <summary>Guards the two below, and that they belong to what <see cref="Poses"/> has.</summary>
        private readonly Lock _standing = new();

        /// <summary>Whether the last pose is that of the project as it stands, see <see cref="PlayerSession.PoseOf"/>; and the last such one from before another came.</summary>
        private bool _stands;
        private PoseState? _stood;
        private (StandingLook? Look, PoseState? Pose, OverlayState? Overlay) _marks;
        private (int Physics, int Drawing, bool HasSound) _told = (-1, -1, true);

        public Played(
            Gpu gpu, Attempt attempt, Func<IWaveDevice>? device, Func<TimeSpan>? clock, Func<bool> isAnotherReady, Action<int>? readingBackdrop, Action<EffectNote> note)
        {
            (_isAnotherReady, _readingBackdrop, _note) = (isAnotherReady, readingBackdrop, note);
            (_attempt, _player, _device) = (attempt, attempt.Player!, device);
            (Files, FilesEffects) = (Project.Document, Project.Effects);
            Remember();
            _calculation = CancellationTokenSource.CreateLinkedTokenSource(attempt.Cancel);
            _player.Cancel = _calculation.Token;
            CreateRenderer(gpu);
            _sound = OpenSound();
            Playback = new Playback(PlayRange.In(Project.Document.Settings), _sound, clock, Project.LastFrame);
        }

        public Project Project => _player.Physics.Project;

        /// <summary>The newest edit that no picture has had yet. Guarded by the gate of the session, other than all else here.</summary>
        public PmmDocument? Wanted { get; set; }

        /// <summary>An edit whose picture was given up: the project here is without it. Null when there is none, or something newer came. Guarded as that.</summary>
        public PmmDocument? GivenUp { get; set; }

        /// <summary>Which models and accessories an edit has to have for <see cref="Wanted"/>. Guarded as that.</summary>
        public PmmDocument Files { get; private set; }

        /// <summary>The .emm that belongs to <see cref="Files"/>. Guarded as that.</summary>
        public EmmData? FilesEffects { get; private set; }

        /// <summary>Guarded as <see cref="Wanted"/>.</summary>
        public FilesOnTheirWay? Loading { get; set; }

        public bool IsTrying => _trial is not null;

        /// <summary>Under the gate of the session: the project has all that was given to it.</summary>
        public bool IsComplete => !IsTrying && Loading is null && Wanted is null && GivenUp is null;

        /// <summary>Whether the user did not want to wait for the picture that is being calculated.</summary>
        public bool IsCalculationGivenUp => _calculation.IsCancellationRequested;

        /// <summary>Of the last picture, also while there is no renderer.</summary>
        public ImmutableArray<string> UnusableEffects { get; private set; } = [];

        /// <inheritdoc cref="UnusableEffects"/>
        public BackdropSize? FilmSize { get; private set; }

        /// <inheritdoc cref="UnusableEffects"/>
        public BackdropSize? PictureSize { get; private set; }

        /// <summary>What the last picture says about its files.</summary>
        /// <returns>Whether the <see cref="Effects"/> are others now.</returns>
        public bool NoteFiles(object gate)
        {
            (UnusableEffects, FilmSize, PictureSize) = (Renderer.UnusableEffects, Renderer.FilmSize, Renderer.PictureSize);
            if (Renderer.EffectsByThemselves is not { } scene || Effects?.IsOf(Project, scene) == true)
            {
                return false;
            }

            var effects = new EffectsInUse(Project, scene);
            lock (gate)
            {
                Effects = effects;
            }

            return true;
        }

        /// <summary>Of the last picture. Guarded by the gate of the session.</summary>
        public EffectsInUse? Effects { get; private set; }

        /// <summary>Of the pictures that were shown.</summary>
        public PoseKeeper Poses { get; } = new();

        public Playback Playback { get; }

        /// <summary>What <see cref="Next"/> has shown last.</summary>
        public PlayPoint Point { get; private set; }

        /// <summary>For a measurement: the time of the sound that is heard now; null when there is none.</summary>
        public TimeSpan? Heard => _sound?.Position;

        public StepTime? PhysicsTime
        {
            set => _player.Physics.Time = value;
        }

        public PlayOptions Options
        {
            set => _player.Options = value;
        }

        public FrameRenderer Renderer { get; private set; }

        private bool _hasRenderer;

        /// <summary>Goes with the renderer, so that an export and another project find the films free.</summary>
        private BackdropFilms _films;
        private readonly Func<bool> _isAnotherReady;
        private readonly Action<int>? _readingBackdrop;
        private readonly Action<EffectNote> _note;

        /// <summary>The <see cref="Scene.Project.MissingEffects"/> that were told.</summary>
        private IReadOnlyDictionary<string, string> _missing = new Dictionary<string, string>();

        [MemberNotNull(nameof(Renderer), nameof(_films), nameof(_drawing))]
        public void CreateRenderer(Gpu gpu)
        {
            // Nobody gives up files while there is no renderer, see _isTrialOpen.
            _drawing?.Dispose();
            _drawing = CancellationTokenSource.CreateLinkedTokenSource(_attempt.Cancel);
            _films = new BackdropFilms(_drawing.Token) { IsHurried = _isAnotherReady, Reading = _readingBackdrop };
            Renderer = new FrameRenderer(gpu, watchesFiles: true, _drawing.Token) { KeepsLog = false, KnowsAllSizes = true, BackdropFilms = _films, EffectNoted = _note };
            _hasRenderer = true;
            _told = (-1, -1, true);
        }

        /// <summary>For any thread: another project is ready to come in place of this one, so it is not to wait for the film behind it.</summary>
        public void Hurry() => _films.Wake();

        /// <summary>The GPU is gone, or something else needs it. What plays stops where it is.</summary>
        public void ReleaseRenderer(object gate)
        {
            Playback.Halt();
            DisposeRenderer();

            // New files are not to blame. They are drawn with the next GPU.
            Keep(gate, isSure: true);
        }

        /// <summary>Once, also when no other one could be made after it.</summary>
        private void DisposeRenderer()
        {
            if (_hasRenderer)
            {
                _hasRenderer = false;
                try
                {
                    Renderer.Dispose();
                }
                finally
                {
                    _films.Dispose();
                }
            }
        }

        public void RenewRenderer(Gpu gpu)
        {
            DisposeRenderer();
            CreateRenderer(gpu);
        }

        /// <summary>Something else has posed the models: the next picture calculates everything, from its frame on.</summary>
        public void ShowAnew() => _player.Jump();

        /// <summary>Converts all effects of the first picture and lets settle what they keep from frame to frame.</summary>
        public void Prepare(Size? size)
        {
            var state = Next(size ?? new Size(Project.Width, Project.Height), null)!;
            for (var i = 1; i < FrameRenderer.FramesUntilStill; i++)
            {
                Renderer.Render(state);
            }
        }

        /// <summary>See <see cref="Picture"/>.</summary>
        /// <returns>Null when another project is ready, and the right picture of the film behind this one is not.</returns>
        public PictureTaken? Take(Gpu gpu)
        {
            _films.HasHurried = false;
            _player.ShowsAxes = true;

            // As in a film with 30 pictures a second, whatever the window shows.
            _player.FollowsFrameRate = false;
            try
            {
                var state = Next(new Size(Project.Width, Project.Height), null)!;
                for (var i = 1; i < FrameRenderer.FramesUntilStill; i++)
                {
                    Renderer.Render(state);
                }

                var pixels = gpu.ReadBack(Renderer.Render(state));
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
                }

                return _films.HasHurried ? null : new PictureTaken(new(state.Width, state.Height, pixels), [.. Renderer.FilesOf(state)]);
            }
            finally
            {
                (_player.ShowsAxes, _player.FollowsFrameRate) = (false, true);
            }
        }

        /// <summary>Nobody can see the window: new files are drawn even so, for nobody. If they cannot be, it has to be known before the project keeps them.</summary>
        public void Prove(Size? size) => Renderer.Render(Next(size ?? new Size(Project.Width, Project.Height), null)!);

        /// <summary>The next picture has the edit.</summary>
        public void Use(PmmDocument document)
        {
            _player.Use(Project.With(document));
            _isEdited = true;
            Playback.LastKey = Project.LastFrame;
        }

        /// <summary>Under the gate of the session.</summary>
        public void GiveUpLoading()
        {
            Loading?.End();
            Loading = null;
        }

        /// <summary>Under the gate of the session: the files are there, but no picture has them yet.</summary>
        public bool GiveUpTrial()
        {
            if (!_isTrialOpen)
            {
                return false;
            }

            _calculation.Cancel();
            if (!_isCalculating)
            {
                // Else it ends there, and the renderer has seen nothing of these files.
                _drawing.Cancel();
            }

            return true;
        }

        /// <summary>Under the gate of the session.</summary>
        public void GiveUpCalculation()
        {
            if (!_calculation.IsCancellationRequested)
            {
                (AskedThen, _wantedThen) = (Playback.Asked, Wanted);
                _calculation.Cancel();
            }
        }

        /// <summary><see cref="Playback.Asked"/> when the calculation was given up. Guarded as the token.</summary>
        public (int Begins, int Plays) AskedThen { get; private set; }

        /// <summary>And <see cref="Wanted"/>: that is given up with it, as nobody waits for what was to come after.</summary>
        private PmmDocument? _wantedThen;

        /// <summary>For any thread: see <see cref="PlayerSession.SeenDocument"/>. It is the document that was given to the session, as long as that has not become another one with files that came.</summary>
        public PmmDocument? SeenDocument => Volatile.Read(ref _seen);

        /// <summary>The next picture can be given up as well. No longer by <see cref="Attempt.Cancel"/>, as when it is opened: the last one before the window closes is still shown.</summary>
        public void ListenAgain(object gate)
        {
            lock (gate)
            {
                var old = _calculation;
                _calculation = new CancellationTokenSource();
                _player.Cancel = _calculation.Token;
                old.Dispose();
            }
        }

        /// <summary>The picture that is being calculated is not wanted: all is as with the one before, and the film stands there.</summary>
        public void GoBackToLast(object gate)
        {
            var ((point, isEdited, place), document) = (_last!.Value, Project.Document);
            _player.GoBack(place, place.Project);
            (_isEdited, _isCalculating, _begins) = (isEdited, false, point.Begins);
            Playback.LastKey = Project.LastFrame;
            Playback.GoBackTo(point, _seen ?? Project.Document, AskedThen);
            lock (gate)
            {
                if (Wanted is null)
                {
                    GivenUp = !ReferenceEquals(document, Project.Document) ? document : null;
                }
                else if (ReferenceEquals(Wanted, _wantedThen))
                {
                    // Else the next picture would have it at the frame to which the film has gone back, and move the bodies there.
                    (GivenUp, Wanted) = (Wanted, null);
                }

                _wantedThen = null;
            }

            ListenAgain(gate);
        }

        /// <summary>Under the gate of the session: what is read, if it is. From now on edits are for that.</summary>
        public FilesOnTheirWay? TakeLoaded()
        {
            if (Loading is not { Project: not null } files)
            {
                return null;
            }

            _left = (Wanted, GivenUp);
            (Loading, Files, FilesEffects, Wanted, GivenUp) = (null, files.Document, files.Effects, null, null);
            _isTrialOpen = true;
            return files;
        }

        /// <summary>The next picture has the files. Until <see cref="Keep"/> or <see cref="GoBack"/> the film stands still, as effects may have to be converted.</summary>
        public void Try(FilesOnTheirWay files)
        {
            Playback.Hold();
            (_trial, _lastBefore) = ((files, Project, _isEdited, _player.Last!), (_last, _seen));
            var project = files.Project!;
            _player.Use(project.Document == files.Document ? project : project.With(files.Document));
            _isEdited = true;
            Playback.LastKey = Project.LastFrame;
        }

        /// <summary>It could be drawn.</summary>
        /// <param name="isSure">Also when the user has just given it up.</param>
        /// <exception cref="OperationCanceledException">The user has given it up.</exception>
        public void Keep(object gate, bool isSure = false)
        {
            if (_trial is not var (files, before, _, _))
            {
                return;
            }

            bool isGivenUp;
            lock (gate)
            {
                isGivenUp = _calculation.IsCancellationRequested;
                if (isGivenUp && !isSure)
                {
                    throw new OperationCanceledException();
                }

                _isTrialOpen = false;
            }

            if (isGivenUp)
            {
                ListenAgain(gate);
            }

            _trial = null;
            _told = (-1, -1, true);
            Remember();
            if (Project.Sound != before.Sound)
            {
                var (old, sound) = (_sound, OpenSound());
                lock (gate)
                {
                    _sound = sound;
                    if (_attempt.Cancel.IsCancellationRequested)
                    {
                        sound?.Dispose();
                    }
                }

                Playback.Sound = sound;
                old?.Dispose();
            }

            Playback.Release();
            files.End();
        }

        /// <summary>It cannot be drawn: all is as before.</summary>
        public void GoBack(object gate, Gpu gpu, Exception error)
        {
            var (files, before, wasEdited, place) = _trial!.Value;
            _trial = null;
            (_last, _seen) = _lastBefore;
            _player.GoBack(place, before);
            _isEdited = wasEdited;
            Playback.LastKey = Project.LastFrame;
            lock (gate)
            {
                _isTrialOpen = false;
                (Files, FilesEffects, Wanted, GivenUp) = (before.Document, before.Effects, _left.Wanted, _left.GivenUp);
                GiveUpLoading();
            }

            ListenAgain(gate);
            if (!_isCalculating || _drawing.IsCancellationRequested)
            {
                // It has stopped in the middle of a picture.
                RenewRenderer(gpu);
            }

            _isCalculating = false;

            Playback.Release();
            files.End(error);
        }

        private void Remember()
        {
            lock (_accessories)
            {
                _accessories.UnionWith(Project.Document.Accessories.Select(a => (a.Number, (string)a.File)));
            }
        }

        /// <summary>For any thread: whether this project had the accessory already, or has it from the beginning on.</summary>
        public bool Knows(PmmAccessory accessory)
        {
            lock (_accessories)
            {
                return _accessories.Contains((accessory.Number, accessory.File));
            }
        }

        private SoundOutput? OpenSound() => Project.Sound is { } sound ? new SoundOutput(sound, _device?.Invoke()) : null;

        public void ResetBodies() => _player.ResetBodies();

        public void KeepPose(FrameState state)
        {
            var stands = _isEdited && !Point.IsPlaying && Point.Frame == Project.Document.Settings.CurrentFrame;
            lock (_standing)
            {
                if (_stands && !stands)
                {
                    // A film begins. While it plays nothing is edited, so this stays right.
                    _stood = Poses.Pose;
                }

                _stands = stands;
                Poses.Take(Project, state, (float)Point.Frame, _player.Physics.Solved);
            }
        }

        /// <summary>For any thread.</summary>
        public PoseState? PoseOf(PmmDocument document)
        {
            lock (_standing)
            {
                var pose = _stands ? Poses.Pose : _stood;
                return pose is not null && ReferenceEquals(pose.Document, document) && pose.Frame == document.Settings.CurrentFrame ? pose : null;
            }
        }

        /// <summary>The marks for the picture whose pose was kept last. Made anew only when that or the look is another one.</summary>
        public OverlayState? OverlayFor(StandingLook? look)
        {
            if (!_isEdited || Point.IsPlaying || look?.Overlay is not { } make || Poses.Pose is not { } pose)
            {
                _marks = default;
                return null;
            }

            if (_marks.Look != look || _marks.Pose != pose)
            {
                _marks = (look, pose, make(pose));
            }

            return _marks.Overlay;
        }

        /// <summary>See <see cref="ProjectPhysics.Bodies"/>.</summary>
        public System.Collections.Immutable.ImmutableArray<BodyMark> Bodies() => _player.Physics.Bodies();

        /// <summary>From here on it counts anew whether the film behind the scene was waited for.</summary>
        public void BeginPicture() => _films.HasHurried = false;

        /// <summary>See <see cref="FrameRenderer.IsStill"/>. The film behind the scene can still be on its way to the right picture.</summary>
        public bool IsStill(FrameState state, OverlayState? overlay) => Renderer.IsStill(state, overlay) && !_films.HasHurried;

        /// <summary>What to draw now; null when nobody can see it. Then only the time goes on, and with the next picture physics follows.</summary>
        /// <param name="isPoseAsked">What stands still is calculated even so.</param>
        public FrameState? Next(Size? size, StandingLook? look, bool isPoseAsked = false)
        {
            var point = Point = Playback.Next();
            if (point.Begins != _begins)
            {
                _begins = point.Begins;
                _player.Jump();
            }

            if (size is { Width: > 0, Height: > 0 } wanted)
            {
                _player.Size = (wanted.Width, wanted.Height);
            }
            else if (!isPoseAsked || point.IsPlaying)
            {
                return null;
            }

            // What stands still waits for the right picture of the film behind it.
            _films.Waits = !point.IsPlaying;
            var isNow = _isEdited && !point.IsPlaying && point.Frame == Project.Document.Settings.CurrentFrame;
            _isCalculating = true;
            var state = _player.Evaluate(point.Frame, point.IsPlaying, isNow ? PoseSource.Now : PoseSource.Motion);
            _isCalculating = false;
            Interlocked.MemoryBarrier();
            if (IsTrying && _calculation.IsCancellationRequested)
            {
                // Given up in the last moment, see GiveUpTrial: nothing of it is to be drawn.
                _isCalculating = true;
                throw new OperationCanceledException();
            }

            _last = (point, _isEdited, _player.Last!);
            if (point.IsPlaying || point.Frame == Project.Document.Settings.CurrentFrame)
            {
                Volatile.Write(ref _seen, Project.Document);
            }

            return _isEdited && !point.IsPlaying && look is { View: { } view } ? state.With(Seen(state, view, look.LookAt), state.Width, state.Height, state.Time, state.Elapsed) : state;
        }

        private Camera Seen(FrameState state, CameraValues view, (int Model, int Bone)? lookAt)
        {
            if (lookAt is var (model, bone) && Project.Models.FirstOrDefault(m => m.Index == model)?.PlaceOf(bone) is { } place)
            {
                view = view with { Target = place };
            }

            return (view with { FieldOfView = state.Camera.FieldOfView, IsPerspective = state.Camera.IsPerspective }).ToCamera((float)state.Width / state.Height);
        }

        public void TellWarnings(Action<string[]>? tell)
        {
            var now = (_player.Physics.Warnings.Count, Renderer.Warnings.Count, _sound?.Available ?? true);
            if (now != _told)
            {
                _told = now;
                tell?.Invoke(
                [
                    .. Project.Warnings, .. _player.Physics.Warnings, .. Renderer.Warnings,
                    .. now.Item3 ? Array.Empty<string>() : [Texts.NoSoundDevice],
                ]);
            }
        }

        /// <summary>The renderer never hears of an effect whose file was not found.</summary>
        public void TellMissing()
        {
            if (Project.MissingEffects == _missing)
            {
                return;
            }

            var before = _missing;
            _missing = Project.MissingEffects;
            foreach (var (file, reason) in _missing.Where(missing => !before.ContainsKey(missing.Key)))
            {
                _note(new EffectNote(file, 0, reason));
            }
        }

        /// <summary>For good, and what is being converted for it ends. The film goes on without the sound: to stop it could show another frame for a moment.</summary>
        public void Silence()
        {
            _sound?.Dispose();
            _attempt.CancelWork();
        }

        public void Dispose()
        {
            try
            {
                Silence();
                Playback.Stop();
            }
            finally
            {
                Loading?.End();
                _trial?.Files.End();
                DisposeRenderer();
                _calculation.Dispose();
                _drawing.Dispose();
            }
        }
    }
}
