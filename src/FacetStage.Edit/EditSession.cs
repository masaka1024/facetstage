using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>All that undo brings back. The effects are in it because a model takes its own with it when it is removed.</summary>
/// <param name="Effects">The .emm of the project, or null.</param>
public sealed record ProjectContent(PmmDocument Document, EmmData? Effects)
{
    /// <summary>What is changed of the models themselves, by <see cref="PmmModel.Number"/>, and in no file yet: see <see cref="ModelDraftEdits"/>. The <see cref="PmmModel.Data"/> of these has the changes already.</summary>
    public ImmutableDictionary<int, ModelDraft> Drafts { get; init; } = ImmutableDictionary<int, ModelDraft>.Empty;
}

/// <summary>A model that was saved with its changes as a new file.</summary>
/// <param name="File">Full path.</param>
/// <param name="Number">Of the model in the project then.</param>
/// <param name="Stamp">Of the file from which it came, see <see cref="ModelData.SourceStamp"/>.</param>
public sealed record SavedModel(string File, int Number, string Name, string? Stamp, ModelDraft Draft);

/// <summary>
/// A project that is being edited. An edit is a function that makes a new project of the old one; the old one is kept, so undo is simply to go back to it. What
/// did not change is shared by both. For one thread.
/// </summary>
public sealed class EditSession
{
    private static readonly Wording GoingName = new("フレームの移動", "go to frame"), EnteringName = new("カメラ編への切り替え", "switch to camera mode"), SelectingName = new("選択", "select");

    private readonly EditHistory _undo;

    /// <summary>All of these were in <see cref="_undo"/>, so they need no limit of their own.</summary>
    private readonly Stack<EditStep> _redo = new();
    private EditState _now;
    private long _edits, _saved;
    private Gesture? _gesture;

    /// <summary>Changes that are in a file, with the model that they belong to.</summary>
    private readonly List<SavedModel> _savedModels = [];
    private readonly HashSet<string> _modelFiles = new(StringComparer.OrdinalIgnoreCase);
    private bool _isChanging;

    /// <summary>How often the project has become another one.</summary>
    private long _changes;

    /// <summary>By what the project has come to where it is: an edit, or undo or redo. See <see cref="Return"/>.</summary>
    private Way _way;

    /// <summary>What <see cref="GoTo"/> made last. It shows the motion and nothing else, which need not be found out again while the user drags through the frames.</summary>
    private PmmDocument? _shown;

    /// <summary>What could be done again before the last edit, the latest first, and <see cref="_changes"/> after that edit: when it is taken back at once, it can be done again.</summary>
    private (EditStep[] Steps, long Changes)? _undone;

    /// <summary>
    /// Where <see cref="GoTo"/> has been since the last edit, but not where it is; with how many steps in <see cref="_undo"/> since the first. Then <see cref="_changes"/> after it, and all these steps.
    /// </summary>
    private readonly List<(EditState State, int Steps)> _gone = [];
    private long _wentAt;
    private int _goneSteps;

    /// <summary>What <see cref="ComeBack"/> has left behind: a picture can still show it. And <see cref="_changes"/> after that, or after <see cref="GoTo"/> since; with any other change it no longer counts.</summary>
    private (PmmDocument[] Documents, long Changes)? _cameFrom;

    /// <param name="document">As it was read, or a new one. It counts as saved.</param>
    /// <param name="effects">The .emm that belongs to it.</param>
    /// <param name="limit">How many bytes, about, the steps may keep that can be taken back.</param>
    public EditSession(PmmDocument document, EmmData? effects = null, long limit = EditHistory.Usual)
        : this(new ProjectContent(document, effects), limit)
    {
    }

    /// <summary>With changes of its models that were brought back. Those are in no file yet.</summary>
    public EditSession(ProjectContent content, long limit = EditHistory.Usual)
    {
        (_now, _undo) = (new EditState(content, 0), new EditHistory(limit));
        Remember(content.Document);
    }

    /// <summary>All of the project as it is now.</summary>
    public ProjectContent Content => _now.Content;

    public PmmDocument Document => _now.Content.Document;

    public EmmData? Effects => _now.Content.Effects;

    /// <summary>The one that is shown, <see cref="PmmSettings.CurrentFrame"/>.</summary>
    public int Frame => Document.Settings.CurrentFrame;

    /// <summary>Which models have changes that are in no file, by their places in <see cref="PmmDocument.Models"/>. Also after undo has brought back other ones than were saved.</summary>
    public int[] UnsavedModels => Content.Drafts.IsEmpty ? []
        : [.. Document.Models.Index().Where(m => Content.Drafts.TryGetValue(m.Item.Number, out var draft) && !_savedModels.Any(s => s.Stamp == m.Item.Data?.SourceStamp && s.Draft.Equals(draft))).Select(m => m.Index)];

    /// <summary>Full paths of all model files that the project has had since it was opened, also of models that are gone or have another file now: undo and redo lead there again.</summary>
    public IReadOnlyCollection<string> ModelFiles => _modelFiles;

    /// <summary>What <see cref="MarkModelSaved"/> was told and is still true.</summary>
    public IReadOnlyList<SavedModel> SavedModels => _savedModels;

    /// <summary>A model with its changes was saved as a new file. As long as it has just these, nobody is asked about them.</summary>
    /// <param name="file">Full path.</param>
    /// <param name="isSame">Whether another full path means that file too. What was saved there before is in no file any more.</param>
    public void MarkModelSaved(PmmModel model, ModelDraft draft, string file, Func<string, bool> isSame)
    {
        _savedModels.RemoveAll(saved => isSame(saved.File));
        _savedModels.Add(new SavedModel(file, model.Number, model.ShownName, model.Data?.SourceStamp, draft));
    }

    /// <summary>Whether there is something to be saved. Frame and selection are saved, but nobody is asked because of them. The changes of models are no part of a project: see <see cref="UnsavedModels"/>.</summary>
    public bool IsChanged => _now.Edits != _saved;

    /// <summary>Another number after each edit, and the old one again when it is taken back.</summary>
    public long Edits => _now.Edits;

    /// <summary>Between <see cref="BeginGesture"/> and its end, while the frame has to stay.</summary>
    public bool IsInGesture => _gesture is not null;

    /// <summary>What <see cref="Undo"/> would take back, for the user; null when there is nothing.</summary>
    public string? UndoName => _undo.Latest?.Name.ToString();

    public string? RedoName => _redo.TryPeek(out var step) ? step.Name.ToString() : null;

    /// <summary>
    /// The project before and after; the session has the new one already. When only the effects changed both are the same. What a listener throws comes out of the
    /// function that was called, but the project has changed then.
    /// </summary>
    public event Action<PmmDocument, PmmDocument>? Changed;

    /// <summary><see cref="IsInGesture"/> is off again. Not told by <see cref="Changed"/>, as the end of a gesture changes nothing in the project.</summary>
    public event Action? GestureEnded;

    /// <summary>
    /// Edits the project. When the edit is refused, nothing has changed; when it gives back the same project, it was no edit. In a gesture see
    /// <see cref="BeginGesture"/>.
    /// </summary>
    /// <param name="change">Gets the project as it is, or in a gesture as it was when that began.</param>
    /// <param name="name">For the user, in the menu beside 元に戻す.</param>
    /// <exception cref="EditException">The edit is not possible, or it would leave something that leads nowhere (<see cref="PmmCheck"/>) and did not before.</exception>
    public void Do(Wording name, Func<PmmDocument, PmmDocument> change) => Do(name, (ProjectContent content) => With(content, change(content.Document)));

    /// <summary>The same for an edit that changes the effects too.</summary>
    public void Do(Wording name, Func<ProjectContent, ProjectContent> change)
    {
        var from = _gesture?.Start ?? _now;
        var after = Made(from.Content, change);
        if (ReferenceEquals(after, _now.Content))
        {
            return;
        }

        if (ReferenceEquals(after, from.Content))
        {
            // Only a gesture comes here: it is back where it began, as if nothing had been.
            _undo.Pop();
            foreach (var step in _gesture!.Undone!.Reverse())
            {
                _redo.Push(step);
            }

            _gesture.Undone = null;
            Show(from);
            return;
        }

        if (_gesture is null)
        {
            _undo.Push(name, _now);
            _undone = ([.. _redo], _changes + 1);
            _redo.Clear();
        }
        else if (_gesture.Undone is null)
        {
            // It can still be given up, and then nothing shall be lost for it.
            _undo.Push(_gesture.Name, _now, isSure: false);
            _gesture.Undone = [.. _redo];
            _redo.Clear();
        }

        _way = Way.Edit;

        // What only a model has is nothing that the project could save.
        Show(new EditState(after, _gesture is null && ModelDraftEdits.AreAllThatDiffers(_now.Content, after) ? _now.Edits : ++_edits));
    }

    /// <summary>
    /// For a change that edits nothing: what is selected, which model is worked on, which part of the timeline is open. It never makes
    /// <see cref="IsChanged"/> true. In a gesture it is done to the project of its beginning too, so that the next edit does not lose it.
    /// </summary>
    /// <exception cref="EditException">It selects something that is not there.</exception>
    public void Select(Func<PmmDocument, PmmDocument> change)
    {
        ProjectContent Changed(ProjectContent content) => With(content, change(content.Document));
        var after = Made(_now.Content, Changed);
        if (_gesture is not null)
        {
            _gesture.Start = ReferenceEquals(_gesture.Start, _now) ? _now with { Content = after } : _gesture.Start with { Content = Made(_gesture.Start.Content, Changed) };
        }

        if (ReferenceEquals(after, _now.Content))
        {
            return;
        }

        if (EditRules.SelectingIsAStep && _gesture is null)
        {
            _undo.Push(SelectingName, _now);
            _redo.Clear();
        }

        Show(_gesture is { Undone: null } ? _gesture.Start : _now with { Content = after });
    }

    /// <summary>
    /// Another model is worked on, or the camera and what is around the models. As in MMD a camera that is in no key is lost on the way there; here undo brings it back, in カメラ編. Like
    /// <see cref="GoTo"/> it is no change to be saved.
    /// </summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>; null for the camera.</param>
    /// <exception cref="EditException">There is no such model.</exception>
    public void WorkOn(int? model)
    {
        // Not left to the check of all edits: the number can be in the file already, and is then no new problem.
        if (model is { } place && (uint)place >= (uint)Document.Models.Length)
        {
            throw new EditException(Speech.Say("そのモデルは作品にありません。切り替えませんでした。", "That model is not in the project. Nothing was switched."));
        }

        var isEntering = model is null && !Document.View.IsEditingCamera;
        Select(document => document with { View = document.View with { IsEditingCamera = model is null, SelectedModel = model ?? document.View.SelectedModel } });

        // Within a drag the camera of its beginning still counts.
        if (!isEntering || _gesture is not null || Made(_now.Content, content => With(content, NowEdits.WithoutOwnCamera(content.Document))) is var after && ReferenceEquals(after, _now.Content))
        {
            return;
        }

        _undo.Push(EnteringName, _now);
        Show(_now with { Content = after });
    }

    /// <summary>Shows another frame: all values become those of the motion there. What was changed without a key is lost; undo brings it back.</summary>
    /// <exception cref="EditException">There is no such frame.</exception>
    /// <exception cref="InvalidOperationException">There is a gesture, whose edits are meant for the frame at which it began.</exception>
    public void GoTo(int frame)
    {
        if (_gesture is not null)
        {
            throw new InvalidOperationException($"「{_gesture.Name}」の間は、フレームを移動できません。");
        }

        KeyEdits.CheckFrame(frame, Speech.Say("移動できません", "go to"));
        if (frame == Frame)
        {
            return;
        }

        var after = Made(_now.Content, content => With(content, new NowValues(content.Document).At(frame)));
        // What was undone can still be done again: that does not depend on the frame.
        if (_wentAt != _changes)
        {
            _gone.Clear();
            _goneSteps = 0;
        }

        _gone.Add((_now, _goneSteps));
        if (EditRules.GoingIsAStep(!ReferenceEquals(Document, _shown) && NowEdits.HasOwnValues(Document)))
        {
            _undo.Push(GoingName, _now);
            _goneSteps++;
        }

        _cameFrom = _cameFrom is { } came && came.Changes == _changes ? (came.Documents, _changes + 1) : null;
        _wentAt = _changes + 1;
        _shown = after.Document;
        Show(_now with { Content = after });
    }

    /// <summary>
    /// The frame to which <see cref="GoTo"/> has gone cannot be shown: all is as with the picture that was seen last, also what was in no key, as if nobody had gone on from there. The number of the frame
    /// does not say where that is, as the same one can have come twice.
    /// </summary>
    /// <param name="seen">What that picture shows. When it is older than the last edit, which has had no picture yet, that edit stays, if it is of the same frame.</param>
    /// <returns>False when nobody has gone from there or something else was done since; then nothing has changed.</returns>
    public bool ComeBack(PmmDocument seen)
    {
        if (_gesture is not null || _isChanging || _wentAt != _changes || _gone.Count == 0)
        {
            return false;
        }

        var at = LastGone(seen);
        if (at < 0 && (ReferenceEquals(seen, Document) || _gone[0].State.Content.Document.Settings.CurrentFrame != seen.Settings.CurrentFrame))
        {
            return false;
        }

        var (state, before) = _gone[Math.Max(at, 0)];
        for (var steps = _goneSteps - before; steps > 0; steps--)
        {
            _undo.Pop();
        }

        _cameFrom = ([.. _cameFrom is { } came && came.Changes == _changes ? came.Documents : [], .. _gone.Select(gone => gone.State.Content.Document), Document], _changes + 1);
        Show(state);
        return true;
    }

    /// <summary>Whether nothing but <see cref="GoTo"/> and <see cref="ComeBack"/> lies between what a picture shows and what the project is now.</summary>
    public bool HasOnlyGoneFrom(PmmDocument seen) =>
        ReferenceEquals(seen, Document) || (_wentAt == _changes && LastGone(seen) >= 0)
        || (_cameFrom is { } came && came.Changes == _changes && came.Documents.Any(document => ReferenceEquals(document, seen)));

    /// <summary>For <see cref="ComeBack"/>: a picture shows this, so nobody will come back to what was before it, and that need not be kept.</summary>
    public void Forget(PmmDocument seen)
    {
        if (LastGone(seen) is > 0 and var at)
        {
            _gone.RemoveRange(0, at);
        }

        if (_cameFrom is { } came && !came.Documents.Any(document => ReferenceEquals(document, seen)))
        {
            _cameFrom = null;
        }
    }

    private int LastGone(PmmDocument document) => _gone.FindLastIndex(gone => ReferenceEquals(gone.State.Content.Document, document));

    /// <summary>
    /// Until it is disposed, all edits together are one step, with this name: for a drag, which edits again with every movement. Each edit gets the project as it was
    /// when the gesture began, not what the last one made of it, so it has to do the whole way since then: keys that were only passed are still there. When one gives
    /// that project back, the step goes again. There is no undo or redo meanwhile, and the frame stays.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is one already.</exception>
    public IDisposable BeginGesture(Wording name) =>
        _gesture = _gesture is null ? new Gesture(this, name, _now) : throw new InvalidOperationException($"「{_gesture.Name}」がまだ終わっていません。");

    /// <summary>A gesture that has ended goes on as if it had not, unless something else was done since: for the wheel, of which nobody can say when it is let go.</summary>
    /// <returns>Whether it does. Then it has to be disposed again.</returns>
    public bool Resume(IDisposable gesture)
    {
        if (_gesture is not null || gesture is not Gesture ended || ended.End != _changes)
        {
            return false;
        }

        _gesture = ended;
        return true;
    }

    /// <returns>Whether there was something to take back.</returns>
    public bool Undo()
    {
        if (_gesture is not null || _isChanging || _undo.Pop() is not { } step)
        {
            return false;
        }

        _redo.Push(step with { State = _now });
        _way = Way.Undo;
        Show(step.State);
        return true;
    }

    /// <returns>Whether there was something to do again.</returns>
    public bool Redo()
    {
        if (_gesture is not null || _isChanging || !_redo.TryPop(out var step))
        {
            return false;
        }

        _undo.Push(step with { State = _now });
        _way = Way.Redo;
        Show(step.State);
        return true;
    }

    /// <summary>
    /// The project as it is now cannot be shown after all: back to one that can. An edit that has just been made goes for good, so that nobody comes there again by やり直し. When undo has led
    /// here the way back is やり直し, and the other way round; only when nothing can be shown there it is the other direction. Then no step is lost, whatever was done later.
    /// </summary>
    /// <returns>False when there is none, and in a gesture; then nothing has changed.</returns>
    public bool Return(Func<PmmDocument, bool> isPossible) => Return((document, _) => isPossible(document));

    /// <summary>The same when the effects count too.</summary>
    public bool Return(Func<PmmDocument, EmmData?, bool> isPossible)
    {
        var back = Array.FindIndex([.. _undo.Steps], step => isPossible(step.State.Content.Document, step.State.Content.Effects));
        var forth = Array.FindIndex([.. _redo], step => isPossible(step.State.Content.Document, step.State.Content.Effects));
        if (_gesture is not null || _isChanging || (back < 0 && forth < 0))
        {
            return false;
        }

        if (_way != Way.Edit)
        {
            var isForth = forth >= 0 && (_way == Way.Undo || back < 0);
            for (var left = isForth ? forth : back; left > 0; left--)
            {
                // Without anybody looking: these cannot be shown.
                if (isForth)
                {
                    var step = _redo.Pop();
                    _undo.Push(step with { State = _now });
                    _now = step.State;
                }
                else
                {
                    var step = _undo.Pop()!.Value;
                    _redo.Push(step with { State = _now });
                    _now = step.State;
                }
            }

            return isForth ? Redo() : Undo();
        }

        if (back < 0)
        {
            return false;
        }

        // Only the last edit, and nothing was done since: then it is as if it had never been.
        var undone = back == 0 && _undone is { } kept && kept.Changes == _changes ? kept.Steps : [];
        for (; back > 0; back--)
        {
            _undo.Pop();
        }

        var state = _undo.Pop()!.Value.State;
        _redo.Clear();
        foreach (var step in undone.Reverse())
        {
            _redo.Push(step);
        }

        Show(state);
        return true;
    }

    /// <summary>The project as it is now was saved.</summary>
    public void MarkSaved() => MarkSaved(Edits);

    /// <summary>The project was saved as it was then, whatever has been done to it since.</summary>
    /// <param name="edits">What <see cref="Edits"/> was.</param>
    public void MarkSaved(long edits) => _saved = edits;

    private static ProjectContent With(ProjectContent content, PmmDocument document) =>
        ReferenceEquals(document, content.Document) ? content : content with { Document = document };

    /// <summary>What a change makes of the project, looked at but not yet taken.</summary>
    private ProjectContent Made(ProjectContent before, Func<ProjectContent, ProjectContent> change)
    {
        if (_isChanging)
        {
            throw new InvalidOperationException("編集の途中で、別の編集は始められません。");
        }

        _isChanging = true;
        try
        {
            var after = change(before);
            if (after.Drafts.Keys.Where(number => !after.Document.Models.Any(m => m.Number == number)).ToArray() is { Length: > 0 } gone)
            {
                // They go with their model, and come back with it. The next one can get its number.
                after = after with { Drafts = after.Drafts.RemoveRange(gone) };
            }

            return PmmCheck.Added(before.Document, after.Document) is [var problem, ..]
                ? throw new EditException(Speech.Say($"この編集をすると、作品の中に正しくない所ができます。変えませんでした。{problem}", $"This edit would make something in the project incorrect. Nothing was changed. {Speech.Details(problem)}"))
                : after;
        }
        finally
        {
            _isChanging = false;
        }
    }

    private void Show(EditState state)
    {
        var before = Document;
        (_now, _changes) = (state, _changes + 1);
        if (before.Models != Document.Models)
        {
            Remember(Document);
        }

        Changed?.Invoke(before, Document);
    }

    private void Remember(PmmDocument document)
    {
        foreach (var model in document.Models)
        {
            // Of one that could not be read there is only the name in the project.
            if ((model.Data?.SourceFile ?? (Path.IsPathFullyQualified(model.File.Text) ? model.File.Text : null)) is { } file)
            {
                _modelFiles.Add(file);
            }
        }
    }

    private enum Way
    {
        Edit,
        Undo,
        Redo,
    }

    private sealed class Gesture(EditSession session, Wording name, EditState start) : IDisposable
    {
        public Wording Name { get; } = name;

        /// <summary>From which all its edits start.</summary>
        public EditState Start { get; set; } = start;

        /// <summary>What could be done again before its first edit, the latest first; null while it has changed nothing, and so has no step.</summary>
        public EditStep[]? Undone { get; set; }

        /// <summary>When it ended, in <see cref="_changes"/>; null before. Not what it has left behind, as undo leads there again.</summary>
        public long? End { get; private set; }

        public void Dispose()
        {
            if (session._gesture == this)
            {
                (session._gesture, End) = (null, session._changes);
                session._undo.LetOldestGo();
                session.GestureEnded?.Invoke();
            }
        }
    }
}
