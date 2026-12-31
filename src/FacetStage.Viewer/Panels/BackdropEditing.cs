using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Render;

namespace FacetStage.Viewer;

/// <summary>The items of 背景 for the film and the picture behind the scene. The mouse moves them in <see cref="PictureEditing"/>.</summary>
internal sealed class BackdropEditing
{
    /// <summary>MMD has one for both in its UserFile.</summary>
    private const string Folder = "BackGround";

    private readonly PlayerSession _session;
    private readonly Editor _editor;
    private readonly FileAsking _files;

    public BackdropEditing(CommandTable commands, PlayerSession session, Editor editor, FileAsking files)
    {
        (_session, _editor, _files) = (session, editor, files);
        Load(Command.LoadFilm, Texts.BackdropFilmTitle, Texts.BackdropFilmFilter, LoadFilm);
        Load(Command.LoadPicture, Texts.BackdropPictureTitle, Texts.BackdropPictureFilter, LoadPicture);
        Show(Command.ShowFilm, isFilm: true);
        Show(Command.ShowPicture, isFilm: false);
        commands.Attach(Command.Capture3, () => See(Texts.ChangingCapture, isFilm: true, document => SceneEdits.SetSettings(document, s => s with { ScreenCapture = 3 })), () => editor.CanEdit);

        void Load(Command command, string title, string filter, Func<string, Task<bool>> load) => commands.Attach(command, async () =>
        {
            if (files.Open(Folder, title, filter) is { } file)
            {
                await load(file);
            }
        }, () => files.CanDo);

        // ASSUMED: grey when there is none.
        void Show(Command command, bool isFilm) => commands.Attach(command,
            () => See(Texts.Switching(command), isFilm, document => BackdropEdits.Show(document, isFilm, !BackdropEdits.Of(document, isFilm).IsShown)), () => editor.CanEdit && Has(isFilm));
    }

    /// <summary>In place of the one that is there. What comes of it stands in the window.</summary>
    /// <returns>Whether the project has it now.</returns>
    public Task<bool> LoadFilm(string file) => Load(file, isFilm: true);

    /// <inheritdoc cref="LoadFilm"/>
    public Task<bool> LoadPicture(string file) => Load(file, isFilm: false);

    private bool Has(bool isFilm) => BackdropEdits.Of(_editor.Edit!.Document, isFilm).File.Text.Length > 0;

    /// <summary>The first picture is really read: that is all that can show whether Windows has a codec for it.</summary>
    /// <remarks>For any thread. Nothing holds the file afterwards.</remarks>
    internal static BackdropSize Look(string file, bool isFilm)
    {
        if (isFilm)
        {
            using var film = BackdropFilm.Open(file);
            film.Read(0);
            return new BackdropSize(film.Width, film.Height);
        }

        var picture = ImageLoader.Load(file);
        return new BackdropSize(picture.Width, picture.Height);
    }

    private async Task<bool> Load(string file, bool isFilm)
    {
        if (!_files.CanCome(file) || !_files.CanDo || await _files.Read(file, _ => Look(file, isFilm)) is not { } size || !_files.CanDo)
        {
            return false;
        }

        var isSame = BackdropEdits.Of(_editor.Edit!.Document, isFilm).File.Text == file;

        // The project can call it otherwise.
        var isShown = isSame || (_session.Project is { } project && string.Equals(isFilm ? project.Film : project.Picture, file, StringComparison.OrdinalIgnoreCase));
        _editor.Do(isFilm ? Texts.LoadingFilm : Texts.LoadingPicture, (PmmDocument document) => BackdropEdits.Load(document, isFilm, file, size.Width, size.Height));
        if (BackdropEdits.Of(_editor.Edit.Document, isFilm).File.Text != file)
        {
            // Refused, which was said.
            return false;
        }

        if (isShown)
        {
            // It can have been changed by another program since the window has read it. For the project that is no step. Another file is read anyway, and the one before it, which can have gone, is not to be asked for again.
            _session.ReloadBackdrops();
        }

        if (isSame)
        {
            // It can be that it was not there before.
            LookAgain(isFilm);
        }

        return true;
    }

    private void See(Wording name, bool isFilm, Func<PmmDocument, PmmDocument> change)
    {
        _editor.Do(name, change);
        if (BackdropEdits.Of(_editor.Edit!.Document, isFilm).IsShown || _editor.Edit.Document.Settings.ScreenCapture == 3)
        {
            LookAgain(isFilm);
        }
    }

    /// <summary>Where the file was not found when the project was read, nobody was told as long as it was hidden. It can be there now.</summary>
    private void LookAgain(bool isFilm)
    {
        if (Has(isFilm) && _session.Project is { } project && (isFilm ? project.Film : project.Picture) is null)
        {
            _editor.ReadAgain();
        }
    }
}
