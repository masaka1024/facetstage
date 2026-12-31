using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// The way for all edits: what is changed is seen in the picture, kept against a loss, and shown by the window. For the thread of the window. While a film plays or another project is
/// being opened nothing can be edited.
/// </summary>
/// <param name="auto">Null when nothing is to be kept.</param>
/// <param name="panels">Which panels are open, for <see cref="ToSave"/>.</param>
/// <param name="timeline">How wide it is, in the unit of the PMM, and where it begins, also for that; and what the mouse does with bones, as <see cref="PictureEditing.ModeInFile"/> has it.</param>
/// <param name="camera">What the file gets as the camera of now, also for that: see <see cref="PictureEditing.CameraToSave"/>.</param>
internal sealed class Editor(
    PlayerSession session, AutoSave? auto, Func<ImmutableArray<bool>> panels, Func<(int Width, int FirstFrame, int Mode)> timeline, Func<PmmDocument, bool, PmmCameraNow> camera)
{
    /// <summary>After so many milliseconds the user is told what he waits for.</summary>
    private const int Soon = 1000;

    private bool _isOpening, _isExporting;

    /// <summary>For which project files are being read, and for how many things.</summary>
    private (OpenProject? Project, int Count) _reading;

    /// <summary>Ends the wait of the last <see cref="Read"/>; and whether the user has given up the last <see cref="Load"/>.</summary>
    private TaskCompletionSource? _stop;
    private bool _isGivenUp;

    /// <summary>For tests: on the thread that reads, before each file of <see cref="Read"/>.</summary>
    internal Action? Reading { get; set; }

    /// <summary>Whatever can be seen of the project beside the picture may be different now.</summary>
    public event Action? Changed;

    /// <summary>A drag is over, however it ended: what had to wait for that is possible again. The project is as after the last <see cref="Changed"/>.</summary>
    public event Action? GestureEnded;

    /// <summary>An edit was refused; the reason is for the user.</summary>
    public event Action<string>? Refused;

    /// <summary>What takes a while, for the user, and whether it begins or is done. It belongs beside whatever else there is to say.</summary>
    public event Action<Wording, bool>? Told;

    /// <summary>Null when there is none, or it is only played.</summary>
    public OpenProject? Project { get; private set; }

    public EditSession? Edit => Project?.Edit;

    /// <summary>Another project is about to take the place of this one, so an edit would be lost.</summary>
    public bool IsOpening
    {
        get => _isOpening;
        set
        {
            _isOpening = value;
            Changed?.Invoke();
        }
    }

    /// <summary>A film or a picture is being written, which must have the project as it is now.</summary>
    public bool IsExporting
    {
        get => _isExporting;
        set
        {
            _isExporting = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Files are read that belong to the project or are to come into it.</summary>
    public bool IsReading => _reading.Count > 0 && _reading.Project == Project;

    public bool CanEdit => Edit is not null && !IsOpening && !IsReading && !IsExporting && session.Playback is { IsPlaying: false };

    /// <summary>
    /// The last reading of models, accessories and the sound that an edit wanted: done when the picture has them, or with false when it cannot, so that the edit was taken back. An edit that
    /// needs none begins no other.
    /// </summary>
    public Task<bool> Loading { get; private set; } = Task.FromResult(true);

    /// <summary>
    /// The next one, or null. The copies of the one before go only when there is nothing in them that somebody could miss: it is saved, or the user has said that he does not want it. Else
    /// they stay, whatever brought the next one here, and are offered at the next start.
    /// </summary>
    public void Take(OpenProject? project)
    {
        if (Project is { } old)
        {
            old.Edit.Changed -= Show;
            old.Edit.GestureEnded -= TellGestureEnded;
            if ((old.IsGivenUp || !old.IsUnsaved) && !old.HasModelsToLose)
            {
                auto?.Forget(old.File);
                if (old is { Lost: { } lost, KeepsLost: false })
                {
                    auto?.Discard(lost);
                }
            }
        }

        Project = project;
        if (project is not null)
        {
            project.Edit.Changed += Show;
            project.Edit.GestureEnded += TellGestureEnded;
            session.Use(project.Edit.Document);
            session.Playback?.Seek(project.Edit.Frame);
        }

        Changed?.Invoke();
    }

    /// <inheritdoc cref="EditSession.Do(Wording, Func{PmmDocument, PmmDocument})"/>
    public void Do(Wording name, Func<PmmDocument, PmmDocument> change) => Try(edit => edit.Do(name, change));

    /// <inheritdoc cref="EditSession.Do(Wording, Func{ProjectContent, ProjectContent})"/>
    public void Do(Wording name, Func<ProjectContent, ProjectContent> change) => Try(edit => edit.Do(name, change));

    /// <summary>
    /// An edit of the effects, see <see cref="EffectEdits"/>: it gets the project and what the objects get by themselves. Several lines in one go are one step. The effects are read on another
    /// thread; what has not changed keeps all that it has gathered.
    /// </summary>
    /// <param name="readsAgain">The files beside the models are looked at again before, for <see cref="EffectEdits.Reset"/>: somebody can have changed an .emd.</param>
    /// <returns>When the picture has it. False when nothing was edited or the project has gone; a refusal has been said by <see cref="Refused"/>.</returns>
    public async Task<bool> EditEffects(Wording name, Func<ProjectContent, AutomaticEffects?, ProjectContent> change, bool readsAgain = false)
    {
        Settle();
        if (!CanEdit || (readsAgain && !await (Loading = Load(Edit!.Document))) || !CanEdit)
        {
            return false;
        }

        var before = Edit!.Edits;
        Do(name, content => change(content, session.AutomaticEffects));
        return Edit is { } edit && edit.Edits != before && await Loading;
    }

    /// <summary>Reads something for the project on another thread. Until it is there nothing can be edited, so that it comes into the project as it was when the user wanted it.</summary>
    /// <returns>Null when the project has gone meanwhile, however it went, or when the user has given it up, which was said by <see cref="Refused"/>.</returns>
    public async Task<T?> Read<T>(Func<Project, T> read) where T : class
    {
        if (session.Project is not { } loaded || Project is not { } project)
        {
            return null;
        }

        Begin(project);
        try
        {
            var (work, stop) = (Task.Run(() =>
            {
                Reading?.Invoke();
                return read(loaded);
            }), _stop = new TaskCompletionSource());
            if (await Task.WhenAny(work, stop.Task) != work)
            {
                // It reads on until it is done, for nobody.
                _ = work.ContinueWith(gone => gone.Exception, TaskScheduler.Default);
                if (Project == project)
                {
                    Refused?.Invoke(Texts.ReadingGivenUp);
                }

                return null;
            }

            var result = await work;
            return Project == project ? result : null;
        }
        catch (Exception) when (Project != project)
        {
            return null;
        }
        finally
        {
            End(project);
        }
    }

    /// <summary>
    /// The user does not want to wait for the files that are being read: the project stays as it was, with all steps that can be taken back or done again. An edit that has brought the files goes.
    /// </summary>
    public void GiveUpReading()
    {
        if (IsReading)
        {
            _stop?.TrySetResult();
            _isGivenUp |= session.GiveUpLoading();
        }
    }

    /// <inheritdoc cref="EditSession.Select"/>
    public void Select(Func<PmmDocument, PmmDocument> change) => Try(edit => edit.Select(change));

    /// <inheritdoc cref="EditSession.WorkOn"/>
    public void WorkOn(int? model) => Try(edit => edit.WorkOn(model));

    /// <summary>For a drag: until it is disposed all edits together are one step. See <see cref="EditSession.BeginGesture"/>.</summary>
    /// <returns>Null when nothing can be edited now.</returns>
    public IDisposable? BeginGesture(Wording name)
    {
        Settle();
        return CanEdit && Edit is { IsInGesture: false } edit ? edit.BeginGesture(name) : null;
    }

    /// <inheritdoc cref="EditSession.Resume"/>
    public bool Resume(IDisposable gesture)
    {
        Settle();
        return CanEdit && Edit!.Resume(gesture);
    }

    public void Undo() => Try(edit => edit.Undo());

    public void Redo() => Try(edit => edit.Redo());

    /// <summary>Shows another frame, also while nothing can be edited; then the project follows with <see cref="Settle"/>.</summary>
    public void GoTo(double frame)
    {
        if (session.Playback is not { } playback || Edit is { IsInGesture: true } || IsExporting)
        {
            return;
        }

        if (!CanEdit)
        {
            playback.Seek(frame);
            return;
        }

        ComeBack();
        var whole = (int)Math.Clamp(frame, 0, KeyEdits.LastFrame);
        Run(edit =>
        {
            edit.GoTo(whole);
            if (session.SeenDocument is { } seen)
            {
                edit.Forget(seen);
            }
        });
        playback.Seek(whole);
    }

    /// <summary>The film has stopped somewhere: the project goes there too, before anything else is done to it.</summary>
    public void Settle()
    {
        if (CanEdit && Edit is { IsInGesture: false } edit && !ComeBack() && session.Playback is { } playback && (int)playback.Frame != edit.Frame)
        {
            GoTo(playback.Frame);
        }
    }

    /// <summary>
    /// When the user did not want to wait for the picture of a frame, it is as if he had never gone there. That is so also when he is at a frame with the same number by now: there he can have come back without
    /// the pose that is in no key.
    /// </summary>
    /// <returns>False when there is nothing to come back from.</returns>
    private bool ComeBack() =>
        // The last picture can also be one of a film, which was at another frame than the project.
        session.Playback is { Back: { } back } playback && back.Settings.CurrentFrame == (int)playback.Frame && Edit!.ComeBack(back);

    /// <summary>
    /// A project with what the window alone knows: the panels that are open, how wide the timeline is and where it begins, the view of a model, and the range that is played. These are written with the next
    /// save, but are no change to the project: there is no "*" and no question because of them, as somebody who only plays a film does not want to be asked.
    /// </summary>
    /// <param name="waits">For the picture that has the last edits, see <see cref="PictureEditing.CameraToSave"/>.</param>
    public PmmDocument ToSave(OpenProject project, bool waits)
    {
        var (document, range) = (project.Edit.Document, project.Playback.Written);
        var settings = range.Into(document.Settings);
        var (width, first, mode) = timeline();
        if (settings.TimelineState is [_, var most, _, ..] state)
        {
            // The second number is how far the scroll bar of MMD goes.
            settings = settings with { TimelineState = state.SetItem(0, first).SetItem(1, Math.Max(most, first)).SetItem(2, mode) };
        }

        return document with { View = document.View with { OpenPanels = panels(), TimelineWidth = width }, CameraNow = camera(document, waits), Settings = settings };
    }

    /// <summary>The files of the project as it is: one of them can have been changed by another program.</summary>
    public void ReadAgain() => StartLoading(Edit!.Document);

    /// <summary>It was saved, or has another name.</summary>
    public void ShowSaved() => Changed?.Invoke();

    /// <summary>Gives the present state to the auto-save, or takes it back when there is nothing to lose.</summary>
    /// <param name="waits">As for <see cref="ToSave"/>. Not with each edit, but when the copy is about to be written.</param>
    public void Offer(bool waits = false)
    {
        if (auto is null || Project is not { } project)
        {
            return;
        }

        if (!project.NeedsCopy)
        {
            auto.Forget(project.File);
            return;
        }

        var (document, effects, drafts) = (project.Edit.Document, project.Edit.Effects, project.Edit.Content.Drafts);
        var toSave = ToSave(project, waits);
        if (Project != project)
        {
            return;
        }

        if (!ReferenceEquals(document, project.Edit.Document) || !ReferenceEquals(effects, project.Edit.Effects))
        {
            // While it waited for the picture Windows has brought something that edits the project. What was taken before is old now.
            Offer();
            return;
        }

        auto.Offer(project.File, toSave, effects, project.Mmd, drafts);
    }

    private void Try(Action<EditSession> action)
    {
        if (CanEdit)
        {
            Settle();
            Run(action);
        }
    }

    private void Run(Action<EditSession> action)
    {
        try
        {
            action(Edit!);
        }
        catch (EditException error)
        {
            Refused?.Invoke(error.Message);
        }
    }

    /// <summary>What nobody expects ends the program, as in all that the window begins.</summary>
    private async void StartLoading(PmmDocument document) => await (Loading = Load(document));

    private void Begin(OpenProject project)
    {
        _reading = (project, _reading.Project == project ? _reading.Count + 1 : 1);
        Changed?.Invoke();
    }

    private void End(OpenProject project)
    {
        if (_reading.Project == project)
        {
            _reading.Count--;
            if (Project == project)
            {
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Models, accessories or effects have come or gone, by an edit or by undo. The picture stays as it was until it can show them, and nothing is edited meanwhile. When it never can, the step goes.</summary>
    /// <returns>Whether the project has them now; also false when it is another one by now.</returns>
    private async Task<bool> Load(PmmDocument document)
    {
        var (project, hasTold) = (Project!, false);
        var isNew = !session.Has(document, project.Edit.Effects);
        _isGivenUp = false;
        var loading = session.LoadFiles(document, project.Edit.Effects);
        Begin(project);
        if (await Task.WhenAny(loading, Task.Delay(Soon)) != loading && Project == project)
        {
            hasTold = true;
            Told?.Invoke(Texts.PreparingFiles, true);
        }

        var error = await loading;
        End(project);
        if (hasTold)
        {
            Told?.Invoke(Texts.PreparingFiles, false);
        }

        if (Project != project)
        {
            return false;
        }

        if (_isGivenUp)
        {
            _isGivenUp = false;
            var has = session.Has(project.Edit.Document, project.Edit.Effects);
            if (has && isNew)
            {
                // The graphics card was lost at that moment, and the next one draws all that was there.
                return true;
            }

            if (has || project.Edit.Return((document, effects) => session.Has(document, effects)))
            {
                Refused?.Invoke(Texts.ReadingGivenUp);
                return false;
            }

            // Within a drag nothing can be taken back.
            error = Texts.ReadingGivenUp;
        }

        if (error is not null && !session.Has(project.Edit.Document, project.Edit.Effects))
        {
            Refused?.Invoke(project.Edit.Return((document, effects) => session.Has(document, effects)) ? Texts.NotShown(error) : Texts.NotShownAndNotBack(error));
            return false;
        }

        return true;
    }

    private void TellGestureEnded() => GestureEnded?.Invoke();

    private void Show(PmmDocument before, PmmDocument after)
    {
        if (session.Has(after, Edit!.Effects))
        {
            session.Use(after, Edit!.Effects);
        }
        else
        {
            StartLoading(after);
        }

        if (session.Playback is { IsPlaying: false } playback && after.Settings.CurrentFrame != before.Settings.CurrentFrame)
        {
            // Undo can lead to another frame.
            playback.Seek(after.Settings.CurrentFrame);
        }

        Offer();
        Changed?.Invoke();
    }
}
