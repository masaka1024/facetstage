using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// 拡張モデル保存: a model with what was changed of it as a new file, and the questions before such a change could be lost. The file from which the model comes is never written, nor any other that the project uses.
/// </summary>
/// <param name="tell">Shows a sentence in the window.</param>
internal sealed class ModelSaving(PlayerSession session, Editor editor, Questions dialogs, IWin32Window owner, ErrorLog log, Action<string> tell)
{
    /// <summary>A model that was saved, and which the project is to have from now on.</summary>
    /// <param name="Seen">What it has until then.</param>
    private sealed record Saved(int Number, ModelData Seen, string File, ModelData Data);

    /// <summary>Asks about each model whose changes are in no file, by its name. What the user does not want to save goes with the project and not before.</summary>
    /// <returns>Whether the project may go.</returns>
    public bool MayLeave(OpenProject project)
    {
        if (!project.HasModelsToLose)
        {
            return true;
        }

        if (editor.IsReading)
        {
            // The project cannot get a new model now, and a window that closes could not say so.
            tell(Texts.ReadingBeforeModels);
            return false;
        }

        if (session.Playback is { IsPlaying: true } playback)
        {
            // Else the project could not get the new model.
            playback.Stop();
        }

        var toUse = new List<Saved>();
        var isDone = project.Edit.UnsavedModels.Select(place => project.Edit.Document.Models[place].Number).ToArray().All(number => PlaceOf(project, number) is not { } place || MayLose(project, place, toUse));
        Use(toUse);
        project.GivenUpDrafts = isDone ? project.Edit.Content.Drafts : null;
        return isDone;
    }

    /// <summary>The same for one model that is to be removed.</summary>
    public bool MayRemove(OpenProject project, int place) => !project.Edit.UnsavedModels.Contains(place) || MayLose(project, place, null);

    /// <summary>For the menu.</summary>
    /// <returns>Whether it was saved; if not the window says why, or the user has changed his mind.</returns>
    public bool Save(OpenProject project, int place)
    {
        var toUse = new List<Saved>();
        var isSaved = Save(project, place, toUse);
        Use(toUse);
        return isSaved;
    }

    private bool MayLose(OpenProject project, int place, List<Saved>? toUse)
    {
        string[] choices = [Texts.SaveModelButton, Texts.LeaveModelButton, Texts.StayButton];
        return dialogs.AskChoice(owner, Texts.AskSavingModel(SpokenNames.Of(project.Edit.Document.Models[place])), Texts.AboutSavingModel, choices) switch
        {
            0 => Save(project, place, toUse),
            1 => true,
            _ => false,
        };
    }

    /// <param name="toUse">Gets it when the project is to have it; null when nobody is to be asked.</param>
    private bool Save(OpenProject project, int place, List<Saved>? toUse)
    {
        // What is asked for now is saved, whatever comes while a window is open.
        var (model, draft) = (project.Edit.Document.Models[place], ModelDraftEdits.Of(project.Edit.Content, place));
        if (ModelDraftEdits.Refusal(project.Edit.Content, place) is { } cannot)
        {
            tell(cannot);
            return false;
        }

        if (model.Data is not { } data || AskPlace(data) is not var (file, mayReplace) || AskPictures(data, Path.GetDirectoryName(file)!) is not { } pictures)
        {
            return false;
        }

        try
        {
            // All that the project has or had, as undo leads there again, and what it is about to get.
            var used = project.Files.Concat(session.Project is { } shown ? ProjectFile.FilesOf(shown) : []).Concat(project.Edit.ModelFiles).Concat(toUse?.Select(s => s.File) ?? [])
                .Concat(project.File is { } own ? [own, Path.ChangeExtension(own, ".emm")] : []).ToArray();
            var others = project.Edit.SavedModels.Where(s => s.Number != model.Number || s.Stamp != data.SourceStamp).ToArray();
            ModelSaver.Save(data, draft, file, pictures, path => OutputFiles.FindSame(path, used) is not null ? ModelSaver.UsedRefusal(path)
                : others.FirstOrDefault(s => OutputFiles.IsSame(path, s.File)) is { } other ? ModelSaver.SavedRefusal(path, other.Name) : null, mayReplace);
        }
        catch (EditException error)
        {
            tell(error.Message);
            return false;
        }

        project.Edit.MarkModelSaved(model, draft, file, path => OutputFiles.IsSame(file, path));
        editor.Offer();
        editor.ShowSaved();
        if (dialogs.AreOver || toUse is null)
        {
            return true;
        }

        var name = Path.GetFileName(file);
        if (!CanUse(model.Number, data))
        {
            tell(Texts.ModelIsNotUsed(name));
            return true;
        }

        try
        {
            ModelEdits.CheckFile(file);
            if (dialogs.AskChoice(owner, Texts.AskUsingModel(name), Texts.AboutUsingModel, [Texts.UseButton, Texts.KeepOldModelButton]) == 0)
            {
                toUse.Add(new Saved(model.Number, data, file, ModelLoader.Load(file)));
            }
            else
            {
                tell(Texts.ModelIsNotUsed(name));
            }
        }
        catch (EditException refused)
        {
            // It is saved, but the project has no place for this name.
            tell(Texts.Lines(Texts.ModelIsNotUsed(name), refused.Message));
        }
        catch (Exception error)
        {
            tell(Texts.Lines(Texts.ModelIsNotUsed(name), Texts.NotLoaded(name, ErrorText.InWindow(error, log))));
        }

        return true;
    }

    /// <returns>A full path with the ending of the model, and whether there is a file that may go; null when the user has changed his mind.</returns>
    private (string File, bool MayReplace)? AskPlace(ModelData data)
    {
        var (ending, folder) = (ModelSaver.EndingOf(data), Path.GetDirectoryName(data.SourceFile));
        var question = new FileQuestion(Texts.SaveModelTitle, data.Format == ModelFormat.Pmd ? Texts.PmdFilter : Texts.PmxFilter, Directory.Exists(folder) ? folder : null)
        {
            Name = ModelSaver.ProposedName(data), Endings = [[ending]],
        };
        if (dialogs.AskSaveFile(owner, question) is not { } answer)
        {
            return null;
        }

        var file = Path.GetFullPath(answer.File);
        if (Path.GetExtension(file).Equals(ending, StringComparison.OrdinalIgnoreCase))
        {
            // The window has asked about it. What comes there later is somebody else's.
            return (file, File.Exists(file));
        }

        // One kind of model never becomes the other, and the window has asked about another name than this.
        file = Path.GetExtension(file).ToUpperInvariant() is ".PMD" or ".PMX" ? Path.ChangeExtension(file, ending) : file + ending;
        return !File.Exists(file) ? (file, false) : dialogs.Ask(owner, Texts.AskOverwritingOther(Path.GetFileName(file)), Texts.OverwriteButton) ? (file, true) : null;
    }

    /// <returns>Those that are to be copied; null when the user has changed his mind.</returns>
    private IReadOnlyList<ModelPicture>? AskPictures(ModelData data, string folder)
    {
        if (OutputFiles.IsSame(folder, Path.GetDirectoryName(data.SourceFile) ?? ""))
        {
            return [];
        }

        var (missing, others) = ModelSaver.PicturesElsewhere(data, folder);
        if (missing.IsEmpty && others.IsEmpty)
        {
            return [];
        }

        string[] choices = missing.IsEmpty ? [Texts.SaveSoButton, Texts.CancelButton] : [Texts.CopyButton, Texts.WithoutCopyButton, Texts.CancelButton];
        var answer = dialogs.AskChoice(owner, Texts.PicturesElsewhere, Texts.AboutPictures([.. missing.Select(p => p.Name)], others), choices);
        return answer == choices.Length - 1 ? null : answer == 0 ? missing : [];
    }

    private bool CanUse(int number, ModelData seen) =>
        editor is { CanEdit: true, Project: { } project } && !project.Edit.IsInGesture && PlaceOf(project, number) is { } place && ReferenceEquals(project.Edit.Document.Models[place].Data, seen);

    private static int? PlaceOf(OpenProject project, int number) => project.Edit.Document.Models.Select((m, i) => (m.Number, i)).Where(m => m.Number == number).Select(m => (int?)m.i).FirstOrDefault();

    /// <summary>All in one step.</summary>
    private void Use(List<Saved> saved)
    {
        saved.RemoveAll(s => !CanUse(s.Number, s.Seen));
        if (saved.Count == 0)
        {
            return;
        }

        editor.Settle();
        var (before, notes) = (editor.Edit!.Document, new List<string>());
        editor.Do(Texts.UsingNewModel, (ProjectContent content) => saved.Aggregate(content, (all, s) => ModelDraftEdits.Use(all, PlaceOf(editor.Project!, s.Number)!.Value, s.File, s.Data, session.AutomaticEffects,
            File.Exists(Path.ChangeExtension(s.File, ".emd")) || NamedEffect.Find(s.File) is not null, notes)));
        if (editor.Edit is { } edit && !ReferenceEquals(edit.Document, before))
        {
            tell(Texts.Lines([.. saved.Select(s => Texts.ModelIsUsed(Path.GetFileName(s.File))), .. notes.Distinct()]));
        }
    }
}
