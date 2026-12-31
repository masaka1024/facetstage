using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>Brings projects into the window: from a file, a new one, or one that was not saved the last time. The present one stays until the next is whole.</summary>
/// <param name="auto">Null when nothing is kept, and nothing brought back.</param>
/// <param name="isOnlyPlayed">Then the project stays as it was read, and stands at its first frame.</param>
internal sealed class ProjectOpener(
    PlayerSession session, Editor editor, Saving saving, MmdFinder finder, AutoSave? auto, Questions dialogs, IWin32Window owner, NoticeBar notice, ErrorLog log, bool isOnlyPlayed)
{
    private Pending? _opening;

    /// <summary>A project has taken the place of the present one. Says whether its MMD is known.</summary>
    public event Action<bool>? Opened;

    /// <summary>It came to nothing; why, or null when the user has given it up.</summary>
    public event Action<string?>? Failed;

    /// <summary>What the notice is to say when nothing is being opened any more; empty for nothing.</summary>
    public event Action<string>? Ended;

    /// <summary>The file that is being opened, or null.</summary>
    public string? File { get; private set; }

    public bool IsOpening => _opening is not null;

    /// <summary>The window is gone, and nothing is to be shown.</summary>
    private bool IsClosed => dialogs.AreOver;

    /// <summary>A question is open, a film is being written or the window is gone: then nothing new begins.</summary>
    private bool IsBusy => dialogs.AreOpen || IsClosed || editor.IsExporting;

    /// <summary>When the program starts: first the work that would be lost, then what the user wants to have opened.</summary>
    /// <param name="project">Null for none.</param>
    public async Task Begin(string? project)
    {
        foreach (var work in auto?.Find() ?? [])
        {
            var answer = dialogs.AskLostWork(owner, work);
            if (IsClosed)
            {
                return;
            }

            switch (answer)
            {
                case LostWorkAnswer.Discard:
                    auto!.Discard(work);
                    break;
                case LostWorkAnswer.Restore:
                    await Restore(work);

                    // The user can have begun something else since then.
                    if (project is not null && editor.Project?.Lost == work && !IsBusy && !IsOpening && !Path.GetFullPath(project).Equals(work.File, StringComparison.OrdinalIgnoreCase))
                    {
                        Ended?.Invoke(Texts.NotOpenedForLostWork(Path.GetFileName(project)));
                    }

                    return;
            }
        }

        if (project is not null)
        {
            await Open(project);
        }
        else
        {
            Ended?.Invoke(notice.Message);
        }
    }

    /// <summary>Opens a project in place of the present one, when the user lets that one go. What came of it stands in the window.</summary>
    public async Task Open(string file)
    {
        // Asked first, as saving can change what there is to be opened. Load asks again if that is still needed.
        if (IsBusy || !saving.MayLeave())
        {
            return;
        }

        file = Path.GetFullPath(file);
        var backup = file + ProjectSaver.BackupEnding;
        var fromBackup = !System.IO.File.Exists(file) && System.IO.File.Exists(backup) && dialogs.Ask(owner, Texts.AskBackup(file), Texts.OpenBackupButton);
        await Load(Path.GetFileName(file), file, finder.Find(file), null, needsSaving: fromBackup, (saver, mmd) =>
        {
            saver.Opened(file);
            if (!fromBackup)
            {
                return ProjectFile.Open(file, mmd);
            }

            var effects = Path.ChangeExtension(file, ".emm");
            return Project.LoadCopy(file, backup, System.IO.File.Exists(effects) ? effects : effects + ProjectSaver.BackupEnding, new AssetLocator(mmd, file));
        });
    }

    /// <summary>An empty one without a name.</summary>
    public Task Create() =>
        Load(Texts.NewProject, null, finder.Known, null, needsSaving: false, (_, mmd) => Project.Create(Unnamed(mmd), ModelEdits.NewProject(), new AssetLocator(mmd, Unnamed(mmd))));

    private Task Restore(LostWork work)
    {
        var (drafts, notes, waiting) = (ImmutableDictionary<int, ModelDraft>.Empty, new List<string>(), new List<string>());
        return Load(work.File is null ? Texts.NewProject : Path.GetFileName(work.File), work.File, work.File is null ? finder.Known : finder.Find(work.File), work, needsSaving: true, (saver, mmd) =>
        {
            var place = work.File ?? Unnamed(mmd);
            saver.Restored(work);
            var project = Project.LoadCopy(place, work.SavedAs, Path.ChangeExtension(work.SavedAs, ".emm"), new AssetLocator(mmd, place));
            var restored = ModelDrafts.Restored(new ProjectContent(project.Document, project.Effects), work, notes, waiting);
            drafts = restored.Drafts;

            // The models are to be seen with their changes from the first picture on.
            return drafts.IsEmpty ? project : project.ReadFor(restored.Document, restored.Effects, CancellationToken.None);
        }, () => drafts, notes, waiting);
    }

    /// <summary>A place for what has none. Nothing is read or written there.</summary>
    private static string Unnamed(string mmd) => Path.Combine(mmd, $"{Texts.NewProject}.pmm");

    /// <summary>
    /// What is on its way comes now or never. When it is already drawn, and only this thread has not heard of it, the project before is gone for good; so it is taken in at once.
    /// <see cref="Ended"/> says what came of it, as after every other opening.
    /// </summary>
    public void Settle()
    {
        if (_opening is not { } opening)
        {
            return;
        }

        if (!session.GiveUpOpening())
        {
            // Its first picture is there or it has failed; what is left takes a moment.
            ((IAsyncResult)opening.Result).AsyncWaitHandle.WaitOne();
        }

        if (Finish(opening) is { } result)
        {
            Ended?.Invoke(result.Outcome switch
            {
                Opening.GivenUp => Texts.OpeningStopped(opening.Name),
                Opening.Failed => Texts.NotOpened(opening.Name, result.Error),
                _ => opening.Notes(),
            });
        }
    }

    /// <summary>The only way into the window: opening, a new one, a dropped file and lost work all end here. All other questions come before it.</summary>
    /// <param name="read">On another thread; gets the folder of MMD, or one in place of it.</param>
    /// <param name="drafts">What was changed of its models, once it is read; null for nothing.</param>
    /// <param name="notes">What the user is to be told when it is there.</param>
    /// <param name="waiting">What of them stays in <paramref name="lost"/>, as it can still come back.</param>
    private async Task Load(string name, string? file, string? mmd, LostWork? lost, bool needsSaving, Func<ProjectSaver, string, Project> read, Func<ImmutableDictionary<int, ModelDraft>>? drafts = null,
        IReadOnlyList<string>? notes = null, IReadOnlyList<string>? waiting = null)
    {
        // The dialogs before this can have outlived the window. And whatever has happened behind them, nothing goes without being asked about.
        if (IsBusy || !saving.MayLeave() || IsClosed)
        {
            return;
        }

        var saver = new ProjectSaver(mmd);
        Project? loaded = null;
        var result = session.Open(() => loaded = read(saver, mmd ?? Path.GetDirectoryName(file) ?? Path.GetTempPath()));
        var opening = _opening = new Pending(name, result, (project, playback) =>
        {
            var document = lost is null && !isOnlyPlayed ? new NowValues(project.Document).WhenOpened() : project.Document;
            var view = SavedView.Of(document, project.CameraAsRead);
            var content = new ProjectContent(view.Document, project.Effects) { Drafts = drafts?.Invoke() ?? ImmutableDictionary<int, ModelDraft>.Empty };
            editor.Take(isOnlyPlayed ? null
                : new OpenProject(project, new EditSession(content), saver, playback) { View = view, File = file, Mmd = mmd, Lost = lost, NeedsSaving = needsSaving, DraftsBrought = content.Drafts, KeepsLost = waiting is { Count: > 0 } });
            Opened?.Invoke(mmd is not null);
        }, () => loaded, () => string.Join(Environment.NewLine, [.. notes ?? [], .. !isOnlyPlayed && loaded?.Document.Models.Any(BakeEdits.IsBaked) == true ? [Texts.IsBaked] : Array.Empty<string>()]));
        (File, editor.IsOpening) = (file, true);
        notice.Wait(Texts.IsOpening(name), () => session.GiveUpOpening());

        // What went wrong is looked at afterwards.
        await ((Task)result).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        var isWanted = opening == _opening;
        if (Finish(opening) is not { } end)
        {
            return;
        }

        if (end.Outcome != Opening.Done)
        {
            Failed?.Invoke(end.Error);
        }

        if (isWanted && !IsClosed)
        {
            Ended?.Invoke(end.Outcome == Opening.Failed ? Texts.NotOpened(name, end.Error) : end.Outcome == Opening.Done ? opening.Notes() : "");
        }
    }

    /// <summary>Takes it in, when it has come.</summary>
    /// <returns>Null when that was done before, or there is no window any more.</returns>
    private OpeningResult? Finish(Pending opening)
    {
        if (IsClosed || opening.IsFinished)
        {
            return null;
        }

        opening.IsFinished = true;
        var result = opening.Result.Exception is { InnerException: { } error }
            ? new OpeningResult(Opening.Failed, ErrorText.InWindow(error, log)) // A fault of this program. The present project is whole.
            : opening.Result.Result;

        // The drawing can have ended meanwhile.
        if (result.Outcome == Opening.Done && session is { Project: { } project, Playback: { } playback } && project.Document.IsOfSameProject(opening.Loaded()!.Document))
        {
            opening.Take(project, playback);
        }
        else if (editor.Project is { } present)
        {
            // It stays after all, so whatever the user has said about it was about something else.
            (present.IsGivenUp, present.GivenUpDrafts) = (false, null);
        }

        if (opening == _opening)
        {
            Stop();
        }

        return result;
    }

    /// <summary>Nothing is being opened any more.</summary>
    public void Stop() => (_opening, File, editor.IsOpening) = (null, null, false);

    /// <summary>A project on its way.</summary>
    /// <param name="Take">Puts it in the place of the present one.</param>
    /// <param name="Loaded">What was read; null before that.</param>
    /// <param name="Notes">For the user, when it is there; empty for nothing.</param>
    private sealed record Pending(string Name, Task<OpeningResult> Result, Action<Project, Playback> Take, Func<Project?> Loaded, Func<string> Notes)
    {
        public bool IsFinished { get; set; }
    }
}
