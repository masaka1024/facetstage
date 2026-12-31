using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>The project that the user works on, and where it is saved.</summary>
/// <param name="loaded">Its files as they were found.</param>
/// <param name="edit">Of the document of <paramref name="loaded"/>.</param>
/// <param name="playback">Of the same project. Its range belongs to the project and is saved.</param>
internal sealed class OpenProject(Project loaded, EditSession edit, ProjectSaver saver, Playback playback)
{
    /// <summary>Full path; null as long as it has no name.</summary>
    public required string? File { get; set; }

    /// <summary>The folder of its MMD; null when that is not known.</summary>
    public required string? Mmd { get; init; }

    /// <summary>The view with which it came, for <see cref="PictureEditing.Open"/>.</summary>
    public required SavedView View { get; init; }

    public EditSession Edit => edit;

    public ProjectSaver Saver => saver;

    public Playback Playback => playback;

    public FoundFiles Found { get; } = FoundFiles.Of(loaded);

    /// <summary>Full paths of what it was read from: nothing else may be written there.</summary>
    public string[] Files { get; } = [.. ProjectFile.FilesOf(loaded)];

    /// <summary>What it was brought back from, until it is saved.</summary>
    public LostWork? Lost { get; set; }

    /// <summary>Changes of models are in <see cref="Lost"/> that could not come this time, as the files of the models are away or they could not be read. So it stays, whatever becomes of the project, and is offered again.</summary>
    public bool KeepsLost { get; init; }

    /// <summary>
    /// The user has said about this very project that it need not be saved, and another one is on its way or the window closes. Only then its copies go with it. When the other one does
    /// not come, nothing was said.
    /// </summary>
    public bool IsGivenUp { get; set; }

    /// <summary>It stands in no file of its own although nothing was edited since it was opened: it was brought back, or is a version from before.</summary>
    public bool NeedsSaving { get; set; }

    /// <summary>The last time only the project could be saved, and not its list of effects. The two belong together, so until both are written there is a copy of what the window has, however it came to that.</summary>
    public bool IsHalfSaved { get; set; }

    /// <summary>The changes of models that were brought back with it. As long as there are no others, <see cref="Lost"/> has them.</summary>
    public ImmutableDictionary<int, ModelDraft>? DraftsBrought { get; init; }

    /// <summary>The changes of models that the user has said need not be saved, as <see cref="IsGivenUp"/>: these and no others.</summary>
    public ImmutableDictionary<int, ModelDraft>? GivenUpDrafts { get; set; }

    /// <summary>Whether models have changes that are in no file. The project cannot have them, so they are asked about by themselves.</summary>
    public bool HasUnsavedModels => edit.UnsavedModels.Length > 0;

    /// <summary>The same without those that need not be saved.</summary>
    public bool HasModelsToLose => HasUnsavedModels && !ReferenceEquals(GivenUpDrafts, edit.Content.Drafts);

    /// <summary>Whether the program itself has to keep it. What was only brought back is still where it was found.</summary>
    public bool NeedsCopy => IsHalfSaved || edit.IsChanged || (HasUnsavedModels && !(Lost is not null && ReferenceEquals(DraftsBrought, edit.Content.Drafts)));

    /// <summary>Whether something of the project itself would be lost with it.</summary>
    public bool IsUnsaved => NeedsSaving || edit.IsChanged;

    /// <summary>For the user.</summary>
    public string Name => File is null ? Texts.NewProject : Path.GetFileName(File);
}
