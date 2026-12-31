using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>Saves the project, and asks before anything could be lost by it or without it.</summary>
/// <param name="models">Asks about what was changed of the models themselves, which no project keeps.</param>
/// <param name="tell">Shows a sentence in the window; empty for none.</param>
internal sealed class Saving(Editor editor, AutoSave? auto, ModelSaving models, Questions dialogs, IWin32Window owner, Action<string> tell)
{
    /// <summary>Takes what is half typed: it is a change like any other.</summary>
    public Action? ConfirmTyped { get; set; }

    /// <summary>
    /// Ends the opening that is under way, if there is one: what was on its way is in the window now, or does not come any more, and the window says so.
    /// </summary>
    public Action? Settle { get; set; }

    /// <summary>
    /// The one place that decides whether a project may go. To be asked before the window closes or anything else takes the place of what is there, and again just before that when there
    /// was another question in between; whoever has answered once is not asked twice. First comes what is on its way: it can be here already without the window knowing it, can itself be
    /// work that is in no file, and must not arrive behind the question.
    /// </summary>
    /// <returns>Whether it may go. It is still there, and what the user does not want to save goes with it and not before.</returns>
    public bool MayLeave()
    {
        ConfirmTyped?.Invoke();
        Settle?.Invoke();
        // The models first: the project can have a new one of them then.
        if (editor.Project is { } present && !models.MayLeave(present))
        {
            return false;
        }

        if (editor.Project is not { IsUnsaved: true, IsGivenUp: false } project)
        {
            return true;
        }

        switch (dialogs.AskSave(owner, project.Name, project is { Lost: not null, KeepsLost: false }))
        {
            case SaveAnswer.Save when Save(project):
                return true;
            case SaveAnswer.Discard:
                project.IsGivenUp = true;
                return true;
            default:
                project.GivenUpDrafts = null;
                return false;
        }
    }

    /// <returns>Whether all of it is on the disk now. If not the window says why, or the user has changed his mind.</returns>
    public bool Save() => editor.Project is { } project && Save(project);

    public bool SaveAs() => editor.Project is { } project && SaveAs(project);

    // From here on it is always the project that the question was about, and never the one that the editor has by now.
    private bool Save(OpenProject project) => project.File is { } file ? SaveTo(project, file) : SaveAs(project);

    private bool SaveAs(OpenProject project) => dialogs.AskSaveAs(owner, project.File ?? $"{Texts.NewProject}.pmm") is { } file && SaveTo(project, Path.GetFullPath(file));

    private bool SaveTo(OpenProject project, string file)
    {
        var losses = project.Saver.LostByOverwriting(file, project.Edit.Document);
        if ((losses.Length > 0 && !dialogs.Ask(owner, Texts.AskOverwriting(losses), Texts.OverwriteButton)) || !MayOverwriteNewer(project, file))
        {
            return false;
        }

        long written;
        var result = Write();
        while (result.IsChangedOutside)
        {
            if (!dialogs.Ask(owner, Texts.AskOverwritingOutside(result.Error), Texts.OverwriteButton))
            {
                return false;
            }

            project.Saver.Opened(file);
            result = Write();
        }

        if (dialogs.AreOver)
        {
            // Windows has ended the window behind the question. The copy stays, as nobody can take it away any more; the next start offers it once.
            return result.Done;
        }

        if (!result.Done)
        {
            tell(result.Error ?? "");
            return false;
        }

        var old = project.File;
        project.File = file;
        if (result.Error is { } error)
        {
            // Only the list of effects is missing. The copies stay until that is saved, too, under the name that the project has now.
            if (old != file)
            {
                auto?.Forget(old);
            }

            project.NeedsSaving = project.IsHalfSaved = true;
            editor.Offer();
            tell(error);
            editor.ShowSaved();
            return false;
        }

        project.Edit.MarkSaved(written);
        project.NeedsSaving = project.IsHalfSaved = false;
        var lost = project.Lost;
        project.Lost = null;
        if (project.NeedsCopy)
        {
            // What came meanwhile needs its copy again, and so do the changes of models, which are not in the project. The copies from before go only when the new one is there.
            editor.Offer();
            if (project.HasUnsavedModels)
            {
                auto?.WriteNow();
            }
        }
        else
        {
            auto?.Forget(file);
        }

        if (auto?.Problem is null || !project.HasUnsavedModels)
        {
            if (old != file)
            {
                auto?.Forget(old);
            }

            if (lost is not null && !project.KeepsLost)
            {
                auto?.Discard(lost);
            }
        }

        // The window can have been about to close, and then stays: that has to be explained.
        tell(string.Join(Environment.NewLine, project.IsUnsaved ? result.Notes.Append(Texts.ChangedWhileSaving) : result.Notes));
        editor.ShowSaved();
        return !project.IsUnsaved;

        // While it waits for the picture, Windows can bring something that edits the project. So all that is written is taken before, and what it was is remembered.
        SaveResult Write()
        {
            (written, var effects) = (project.Edit.Edits, project.Edit.Effects);
            return project.Saver.Save(file, editor.ToSave(project, waits: true), effects, project.Found);
        }
    }

    /// <summary>What was brought back is older than what stands in the file, if somebody has worked on that since then.</summary>
    private bool MayOverwriteNewer(OpenProject project, string file) =>
        project.Lost is not { File: { } from } lost || !from.Equals(file, StringComparison.OrdinalIgnoreCase) || !File.Exists(file) || File.GetLastWriteTime(file) is var time && time <= lost.Time
        || dialogs.Ask(owner, Texts.AskOverwritingNewer(file, lost.Time), Texts.OverwriteButton);
}
