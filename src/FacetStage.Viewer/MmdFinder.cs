using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>Which MMD a project belongs to.</summary>
/// <param name="commanded">From the command, until the user chooses another one.</param>
internal sealed class MmdFinder(PlayerSettings settings, string? commanded, IMainDialogs dialogs, IWin32Window owner)
{
    /// <summary>Chosen in the menu while that project was open. Until the program ends.</summary>
    private readonly Dictionary<string, string> _chosen = new(StringComparer.OrdinalIgnoreCase);

    private string? _commanded = commanded;

    /// <summary>The user did not want to say where MMD is; asked again only when the program is started anew.</summary>
    private bool _isAsked;

    /// <summary>For the list of warnings: why the folder could not be written down; null when all is well.</summary>
    public Wording? Problem { get; private set; }

    /// <summary>There is another <see cref="Problem"/>.</summary>
    public event Action? Changed;

    /// <summary>Where to begin to look for a project; null when there is no better place than the last one.</summary>
    public string? ProjectFolder => (_commanded ?? settings.MmdFolder) is { } mmd && Path.Combine(mmd, "UserFile") is var folder && Directory.Exists(folder) ? folder : null;

    /// <summary>For what does not come from a file. Nobody is asked.</summary>
    public string? Known => Usable(_commanded) ?? Usable(settings.MmdFolder);

    /// <summary>
    /// That of the command, the one that the user has chosen for this very project, the one in which the project lies, as MMD itself does it, or that of the settings. When none of them
    /// is there the user is asked. Null when he does not say it.
    /// </summary>
    public string? Find(string project)
    {
        if ((Usable(_commanded) ?? Usable(_chosen.GetValueOrDefault(project)) ?? MmdFolder.Around(project) ?? Usable(settings.MmdFolder)) is { } known)
        {
            return known;
        }

        if (!_isAsked && dialogs.AskMmdFolder(owner, null) is { } folder)
        {
            Keep(folder);
            return folder;
        }

        _isAsked = true;
        return null;
    }

    /// <summary>The user chooses another MMD.</summary>
    /// <param name="project">For which he does it; null for none.</param>
    /// <returns>Whether he did.</returns>
    public bool Ask(Func<string?> project)
    {
        if (dialogs.AskMmdFolder(owner, settings.MmdFolder) is not { } folder)
        {
            return false;
        }

        Keep(folder);
        if (project() is { } file)
        {
            _chosen[file] = folder;
        }

        return true;
    }

    private static string? Usable(string? folder) => folder is not null && MmdFolder.Problem(folder) is null ? folder : null;

    private void Keep(string folder)
    {
        _commanded = null;
        Problem = settings.SetMmdFolder(folder) is { } problem ? Wording.Of(() => Texts.FolderNotKept(problem)) : null;
        Changed?.Invoke();
    }
}
