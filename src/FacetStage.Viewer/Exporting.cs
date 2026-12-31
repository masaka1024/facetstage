using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// AVIファイルに出力 and 画像ファイルに出力: asks what is needed, has it written, and says what came of it. The writing itself needs none of this, see <see cref="FilmExporter"/>,
/// <see cref="PlayerSession.Export"/> and <see cref="PlayerSession.Picture"/>.
/// </summary>
internal sealed class Exporting
{
    /// <summary>The names under which the last folders are remembered. MMD has no folder of its own for them.</summary>
    private const string FilmFolder = "Film", PictureFolder = "Picture";

    /// <summary>So many effects are named, and so many warnings repeated.</summary>
    private const int MostNamed = 10;

    private readonly PlayerSession _session;
    private readonly Editor _editor;
    private readonly PlaybackControl _playing;
    private readonly FileAsking _files;
    private readonly Questions _dialogs;
    private readonly IWin32Window _owner;
    private readonly PlayerSettings _settings;
    private readonly AutoSave? _auto;
    private readonly Messages _messages;
    private readonly Func<CodecAccess> _codecs;

    /// <param name="files">Asks for the names.</param>
    /// <param name="codecs">Asked with every film, as one can have been installed meanwhile.</param>
    public Exporting(CommandTable commands, PlayerSession session, Editor editor, PlaybackControl playing, FileAsking files, Questions dialogs, IWin32Window owner, PlayerSettings settings, AutoSave? auto,
        Messages messages, Func<CodecAccess> codecs)
    {
        (_session, _editor, _playing, _files, _dialogs, _owner, _settings, _auto, _messages, _codecs) = (session, editor, playing, files, dialogs, owner, settings, auto, messages, codecs);

        // Also while the film plays: it stops at the picture that the user wants.
        commands.Attach(Command.ExportFilm, ExportFilm, CanBegin);
        commands.Attach(Command.ExportPicture, ExportPicture, CanBegin);

        bool CanBegin() => editor is { Edit.IsInGesture: false, IsOpening: false, IsReading: false, IsExporting: false } && session.Playback is not null;
    }

    /// <summary>The project with all edits, also those that no picture has had yet.</summary>
    private Project Present => _session.Project!.With(_editor.Edit!.Document);

    private void Stand()
    {
        _playing.Halt();
        _editor.Settle();
    }

    private void ExportFilm()
    {
        Stand();
        var project = _editor.Project!;

        // The kind of the last time comes first.
        string[] first = _settings.Export.Format == ExportFormat.Mp4 ? [ExportQuestion.Mp4Ending, ExportQuestion.AviEnding] : [ExportQuestion.AviEnding, ExportQuestion.Mp4Ending];
        if (_files.Save(FilmFolder, Texts.SaveFilmTitle, Texts.FilmFilter(first), first[0], [.. first.Select(ending => new[] { ending })]) is not { } file || !IsStillThere(project))
        {
            return;
        }

        // The window for names has asked about that one just now. What comes there later is somebody else's.
        var isThere = File.Exists(file);

        // Each codec is a program of somebody else, and can take this one with it. Already the list of them opens them all.
        if (project.NeedsCopy && _auto is not null)
        {
            _editor.Offer(waits: true);
            _auto.WriteNow();
        }

        if (Prepare(project, file, isThere) is not { } film || !IsStillThere(project))
        {
            return;
        }

        var made = false;
        try
        {
            if (film.Format == ExportFormat.Pictures && !Directory.Exists(film.Place))
            {
                Directory.CreateDirectory(film.Place);
                made = true;
            }

            if (film.Format == ExportFormat.Pictures)
            {
                film = film with { Replaced = FilmExporter.NumberedIn(film.Place, film.Plan, film.Project) };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _dialogs.Tell(_owner, Texts.NotExported, Speech.Details(ErrorText.Of(error)));
            return;
        }

        _editor.IsExporting = true;
        try
        {
            Write(film, made);
        }
        finally
        {
            _editor.IsExporting = false;
        }
    }

    /// <summary>The settings, until there is nothing against them or the user has changed his mind.</summary>
    /// <param name="replaces">Whether the user has said that what is at <paramref name="file"/> may go.</param>
    private Wanted? Prepare(OpenProject project, string file, bool replaces)
    {
        var (first, last) = (project.Playback.Range.First, project.Playback.Range.Last);
        var present = Present;
        var plan = FilmPlan.Of(present) with { First = (int)first, Last = (int)last };
        var question = ExportQuestion.For(file, plan, _settings.Export, _codecs(), plan => FilmExporter.SizeOf(present, plan));
        while (_dialogs.AskExport(_owner, question) is { } answer && IsStillThere(project))
        {
            if (_settings.Keep(ExportOptions.Of(answer, _settings.Export)) is { } problem)
            {
                _messages.Say(Texts.OptionsNotKept(problem));
            }

            var place = ExportQuestion.PlaceOf(file, answer.Format);
            var check = new FilmExporter().Check(present, answer.Plan, place, isCompressed: answer.Format != ExportFormat.Uncompressed);
            if (check.Refusal is { } refusal)
            {
                _dialogs.Tell(_owner, Texts.NotExported, refusal);
                question = question.After(answer);
                continue;
            }

            // The window for names has asked about that name only.
            var mayReplace = replaces;
            if (answer.Format != ExportFormat.Pictures && !OutputFiles.IsSame(place, Path.GetFullPath(file)))
            {
                mayReplace = File.Exists(place);
                if (mayReplace && !_dialogs.Ask(_owner, Texts.AskOverwritingOther(Path.GetFileName(place)), Texts.OverwriteButton))
                {
                    question = question.After(answer);
                    continue;
                }
            }

            string[] questions = [.. BrokenEffects(present) is { } broken ? new[] { broken } : [], .. check.Questions];
            if (questions.Length > 0 && !_dialogs.Ask(_owner, string.Join(Environment.NewLine + Environment.NewLine, [.. questions, .. check.Notes, Texts.AskExportAllTheSame]), Texts.StartExport))
            {
                return null;
            }

            if (questions.Length == 0 && check.Notes.Length > 0)
            {
                _messages.Say(Texts.Lines([.. check.Notes]));
            }

            return IsStillThere(project) ? new Wanted(present, answer.Format, answer.Plan, place, Opener(present, answer)) { Replaces = mayReplace } : null;
        }

        return null;
    }

    private static Func<string, IFilmWriter> Opener(Project project, ExportAnswer answer) => answer.Format switch
    {
        ExportFormat.Pictures => answer.Plan.OpenPictures(project),
        ExportFormat.Mp4 => answer.Plan.OpenMp4(project, answer.Quality),
        _ => answer.Plan.OpenAvi(project, answer.Codec),
    };

    /// <summary>For the user: which effects will be missing in the film; null for none.</summary>
    private string? BrokenEffects(Project project)
    {
        if (!_session.Options.UsesEffects)
        {
            return null;
        }

        var missing = project.Effects?.Tabs.SelectMany(tab => tab.Entries.Append(tab.Default)).Select(entry => entry?.File).OfType<string>().Where(file => file.Length > 0 && !project.EffectFiles.ContainsKey(file)) ?? [];
        string[] names = [.. _session.UnusableEffects.Concat(missing).Select(file => Path.GetFileName(file)).Distinct(StringComparer.OrdinalIgnoreCase)];
        return names.Length == 0 ? null : Texts.EffectsAreMissing(names[..Math.Min(names.Length, MostNamed)], Math.Max(names.Length - MostNamed, 0));
    }

    /// <param name="madeFolder">The folder of the pictures was made for them.</param>
    private void Write(Wanted film, bool madeFolder)
    {
        var running = new RunningExport(film.Place, film.Plan.Count);
        var task = _session.Export(film.Plan, film.Open, film.Place, running.Tell, running.Cancelled, film.Replaces);
        running.Task = task;
        _dialogs.ShowExport(_owner, running);
        if (_dialogs.AreOver)
        {
            // Windows has ended the window, and the session has closed the film. It stays, as nobody can be asked.
            return;
        }

        FilmResult result;
        try
        {
            result = task.GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            Discard(madeFolder, film.Place);
            var text = error is FilmBrokenException { InnerException: { } inner } ? Texts.Lines(error.Message, Speech.Details(ErrorText.InWindow(inner, _settings.Errors))) : Speech.Details(ErrorText.InWindow(error, _settings.Errors));
            if (error is FilmBrokenException { IsReadable: false, File: var broken })
            {
                AskAboutBroken(text, broken);
            }
            else
            {
                _dialogs.Tell(_owner, Texts.NotExported, text);
            }

            return;
        }

        switch (result)
        {
            case { End: FilmEnd.Done, File: { } file }:
                var news = result.Warnings.Except(_messages.Warnings).Take(MostNamed);
                _dialogs.TellExported(_owner, Texts.Lines([Texts.FilmIsWritten(Path.GetFileName(file), result.Pictures), .. news.Select(Speech.Details)]), file);
                break;
            case { End: FilmEnd.Cancelled, File: { } part }:
                AskWhatToKeep(film, part, result.Pictures, madeFolder);
                break;
            case { End: FilmEnd.Cancelled }:
                Discard(madeFolder, film.Place);
                _messages.Say(Texts.ExportCancelled);
                break;
            case { IsReadable: false, File: { } broken }:
                AskAboutBroken(Texts.Lines(result.Error, Texts.FilmIsUnreadable(broken)), broken);
                break;
            default:
                Discard(madeFolder, film.Place);
                _dialogs.Tell(_owner, Texts.NotExported, Texts.Lines(result.Error, result.File is { } kept && result.Error?.Contains(kept, StringComparison.Ordinal) != true ? Texts.PartIsKept(result.Pictures, kept) : null));
                break;
        }
    }

    /// <summary>A film that nobody can play. It may still be worth something to who has a program that mends such files, so it does not go by itself.</summary>
    /// <param name="text">What has happened, and where it is.</param>
    private void AskAboutBroken(string text, string file)
    {
        if (_dialogs.AskKeep(_owner, Texts.NotExported, Texts.Lines(text, Texts.AskKeepingBroken)))
        {
            return;
        }

        try
        {
            File.Delete(file);
            _messages.Say(Texts.BrokenIsDeleted);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _messages.Say(Texts.PartIsNotDeleted(file, ErrorText.Of(error)));
        }
    }

    private void AskWhatToKeep(Wanted film, string part, int pictures, bool madeFolder)
    {
        if (_dialogs.AskKeep(_owner, Texts.ExportCancelled, Texts.AskKeepingPart(pictures, film.Plan.Count, HasReplaced())))
        {
            if (!_dialogs.AreOver)
            {
                _dialogs.TellExported(_owner, Texts.PartIsKept(pictures, part), part);
            }

            return;
        }

        bool HasReplaced() => Enumerable.Range(1, pictures).Any(i => film.Replaced.Contains(PngFilm.FileName(FilmPlan.NameOf(film.Project), i), StringComparer.OrdinalIgnoreCase));

        try
        {
            if (film.Format == ExportFormat.Pictures)
            {
                // Nothing but what this film has written.
                for (var i = 1; i <= pictures; i++)
                {
                    File.Delete(Path.Combine(part, PngFilm.FileName(FilmPlan.NameOf(film.Project), i)));
                }

                Discard(madeFolder, part);
            }
            else
            {
                File.Delete(part);
            }

            _messages.Say(Texts.ExportCancelled);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _messages.Say(Texts.PartIsNotDeleted(part, ErrorText.Of(error)));
        }
    }

    /// <summary>A folder that was made for nothing.</summary>
    private static void Discard(bool madeFolder, string folder)
    {
        try
        {
            if (madeFolder && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An empty folder harms nobody.
        }
    }

    /// <summary>For the user; null when there is a picture, or when the project has gone because it cannot be drawn, which is said elsewhere.</summary>
    /// <param name="now">The project that is there after the export.</param>
    internal static string? WhyNoPicture(PictureTaken? taken, Project? now) => taken is null && now is not null ? Texts.PictureGivenUp : null;

    /// <summary>What nobody expects ends the program, as in all that the window begins.</summary>
    private async void ExportPicture()
    {
        Stand();
        var project = _editor.Project!;
        if (_files.Save(PictureFolder, Texts.SavePictureTitle, Texts.PictureFilter, ".png", [".png"], [".bmp"], [".jpg", ".jpeg"]) is not { } file || !IsStillThere(project))
        {
            return;
        }

        var write = WriterOf(file);
        var name = Path.GetFileName(file);
        var present = Present;
        _editor.IsExporting = true;
        _messages.SayMeanwhile(Texts.WritingPicture, begins: true);
        string? problem = null;
        PictureTaken? taken = null;
        try
        {
            taken = await _session.Picture();
            if (taken is not null)
            {
                problem = await Task.Run(() => Put(taken));
            }
        }
        catch (Exception error)
        {
            problem = error is GpuException { Problem: GpuProblem.OutOfMemory } or OutOfMemoryException ? Texts.FilmWithoutMemory(present.Width, present.Height) : ErrorText.InWindow(error, _settings.Errors);
        }

        if (_dialogs.AreOver)
        {
            return;
        }

        problem ??= WhyNoPicture(taken, _session.Project);
        _editor.IsExporting = false;
        _messages.SayMeanwhile(Texts.WritingPicture, begins: false);
        if (problem is not null)
        {
            _dialogs.Tell(_owner, Texts.PictureNotWritten, Speech.Details(problem));
        }
        else if (taken is not null)
        {
            _dialogs.TellExported(_owner, Texts.PictureIsWritten(name, taken.Image.Width, taken.Image.Height), file);
        }

        string? Put(PictureTaken picture)
        {
            if (ProjectFile.FilesOf(present).Concat(picture.Files) is var files && OutputFiles.FindSame(file, files) is { } used)
            {
                return Texts.FilmOverProject(used);
            }

            try
            {
                OutputFiles.Write(file, stream => write(stream, picture.Image));
                return null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return ErrorText.Of(error);
            }
        }
    }

    /// <summary>The name has the ending of the kind that was chosen.</summary>
    private static Action<Stream, FacetStage.Formats.Image> WriterOf(string file) => Path.GetExtension(file).ToUpperInvariant() switch
    {
        ".BMP" => BmpWriter.Write,
        ".JPG" or ".JPEG" => (stream, picture) => JpegWriter.Write(stream, picture),
        _ => PngWriter.Write,
    };

    /// <summary>While a question was open Windows can have ended the window, or the drawing can have failed.</summary>
    private bool IsStillThere(OpenProject project) => !_dialogs.AreOver && _editor.Project == project && _session.Project is not null;

    /// <param name="Place">The film, or the folder of the pictures.</param>
    private sealed record Wanted(Project Project, ExportFormat Format, FilmPlan Plan, string Place, Func<string, IFilmWriter> Open)
    {
        /// <summary>Whether a film that is there may go, as the user was asked about it.</summary>
        public bool Replaces { get; init; }

        /// <summary>Names of numbered pictures of before that this film can write over.</summary>
        public IReadOnlyList<string> Replaced { get; init; } = [];
    }
}
