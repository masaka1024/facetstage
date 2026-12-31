using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>Which file the user wants for the project or from it, and reading it on a thread of its own.</summary>
/// <param name="owner">Of the small windows.</param>
/// <param name="log">Gets what nobody expects.</param>
/// <param name="say">Tells the user something without a window in his way.</param>
/// <param name="wait">Says what he waits for, and when that is over, with a button to give it up. Null when it is only said.</param>
internal sealed class FileAsking(
    Editor editor, NumberAsking asking, IMainDialogs dialogs, IWin32Window owner, PlayerSettings settings, ErrorLog log, Action<string> say, Action<Wording, bool>? wait = null)
{
    /// <summary>Where the last file of each kind was.</summary>
    private readonly Dictionary<string, string?> _last = [];

    /// <summary>Whether files can come into the project now. In a drag, too, the project has to stay as it is but for that.</summary>
    public bool CanDo => editor.CanEdit && !editor.Edit!.IsInGesture;

    /// <param name="kind">The folder that MMD has for them in its UserFile.</param>
    /// <returns>The whole path; null when the user has changed his mind.</returns>
    public string? Open(string kind, string title, string filter) => Answer(kind, () => dialogs.AskFile(owner, new(title, filter, FolderOf(kind))));

    /// <summary>The same for a file that is to be written.</summary>
    /// <param name="ending">With its dot.</param>
    /// <param name="endings">See <see cref="FileQuestion.Endings"/>.</param>
    public string? Save(string kind, string title, string filter, string ending, params string[][] endings) => SaveNamed(kind, title, filter, ending, editor.Project!.Name, endings);

    /// <inheritdoc cref="Save"/>
    public string? SaveNamed(string kind, string title, string filter, string ending, string name, params string[][] endings) => SaveBeside(null, kind, title, filter, ending, name, endings);

    /// <param name="folder">Where to begin when nothing says something else; null for where Windows was the last time.</param>
    /// <inheritdoc cref="Save"/>
    public string? SaveBeside(string? folder, string kind, string title, string filter, string ending, string name, params string[][] endings)
    {
        var question = new FileQuestion(title, filter, FolderOf(kind) ?? folder) { Name = Path.ChangeExtension(name, ending), Endings = endings };
        return Answer(kind, () => dialogs.AskSaveFile(owner, question) is { } answer ? WithEnding(answer, endings) : null);
    }

    /// <summary>The same for a folder that gets files whose names nobody has to give.</summary>
    /// <param name="folder">As in <see cref="SaveBeside"/>.</param>
    public string? Folder(string? folder, string kind, string title)
    {
        if (asking.Answer(() => dialogs.AskFolder(owner, title, FolderOf(kind) ?? folder)) is not { } chosen)
        {
            return null;
        }

        _last[kind] = chosen;
        return Path.GetFullPath(chosen);
    }

    /// <summary>
    /// The kind that was chosen decides, not the name: an ending of another kind is replaced, and one that means nothing here belongs to the name. The window for names has asked about the
    /// name that was written there, so it is asked again when it has become that of another file.
    /// </summary>
    private string? WithEnding(FileAnswer answer, string[][] endings)
    {
        var ending = Path.GetExtension(answer.File);
        if (endings.Length == 0 || endings[Math.Clamp(answer.Kind, 0, endings.Length - 1)] is not { } right || right.Contains(ending, StringComparer.OrdinalIgnoreCase))
        {
            return answer.File;
        }

        var isKnown = endings.Any(kind => kind.Contains(ending, StringComparer.OrdinalIgnoreCase));
        var file = (isKnown ? answer.File[..^ending.Length] : answer.File) + right[0];
        return !File.Exists(file) || dialogs.Ask(owner, Texts.AskOverwritingOther(Path.GetFileName(file)), Texts.OverwriteButton) ? file : null;
    }

    /// <returns>Null when it cannot be read or the user has given it up, which was said then, or the project is another one by now.</returns>
    public async Task<T?> Read<T>(string file, Func<Scene.Project, T> read) where T : class
    {
        var name = Path.GetFileName(file);
        say(wait is null ? Texts.IsReading(name) : "");
        wait?.Invoke(Texts.IsReading(name), true);
        try
        {
            var result = await editor.Read(read);
            wait?.Invoke(Texts.IsReading(name), false);
            if (result is not null)
            {
                say("");
            }

            return result;
        }
        catch (Exception error)
        {
            wait?.Invoke(Texts.IsReading(name), false);
            say(Texts.NotLoaded(name, ErrorText.InWindow(error, log)));
            return null;
        }
    }

    /// <summary>Asked before anything looks for the file.</summary>
    /// <returns>False when a project can have nothing from there, which was said then.</returns>
    public bool CanCome(string file)
    {
        try
        {
            ModelEdits.CheckFile(file);
            return true;
        }
        catch (EditException refused)
        {
            say(refused.Message);
            return false;
        }
    }

    /// <summary>
    /// For what the project takes the keys or the values of, but not the name, so that it can have any letters. Asked before anything looks for the file: Windows would tell the other PC who
    /// the user is.
    /// </summary>
    /// <returns>False when it may not or cannot come now; the first was said then.</returns>
    public bool CanBeRead(string file)
    {
        if (ForeignPath.Is(file))
        {
            say(Texts.IsOnAnotherPc(file));
            return false;
        }

        return CanDo;
    }

    private string? Answer(string kind, Func<string?> ask)
    {
        if (asking.Answer(ask) is not { } file)
        {
            return null;
        }

        _last[kind] = Path.GetDirectoryName(file);
        return Path.GetFullPath(file);
    }

    /// <summary>ASSUMED: without ﾃﾞﾌｫﾙﾄﾌｫﾙﾀﾞを前回位置とする it is always the one that MMD has for this kind.</summary>
    private string? FolderOf(string kind) => (settings.Window.KeepsLastFolder ? _last.GetValueOrDefault(kind) : null)
        ?? (editor.Project?.Mmd is { } mmd && Path.Combine(mmd, "UserFile", kind) is var folder && Directory.Exists(folder) ? folder : null);
}
