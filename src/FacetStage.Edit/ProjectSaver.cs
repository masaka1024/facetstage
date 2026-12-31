using System.Collections.Immutable;
using System.Security.Cryptography;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <param name="Done">The project itself is on the disk. The .emm can still have failed; then <paramref name="Error"/> says so, and the project counts as not saved until that is well too.</param>
/// <param name="Error">For the user: what went wrong; null when all is well.</param>
/// <param name="Notes">For the user: what he should know although all is well.</param>
public sealed record SaveResult(bool Done, string? Error, ImmutableArray<string> Notes)
{
    /// <summary>
    /// Nothing was saved, because another program has changed the file since it was opened; <see cref="Error"/> says which. When the user wants to save over it nevertheless:
    /// <see cref="ProjectSaver.Opened"/>, then save again.
    /// </summary>
    public bool IsChangedOutside { get; init; }

    /// <summary>For the user: why the .emm alone could not be saved, without the sentence that the project was. Null when that is not what went wrong.</summary>
    public string? ListReason { get; init; }
}

/// <summary>Where the files were found that a project names. What is not in it keeps its place, so that it can be found when it comes back.</summary>
/// <param name="places">The place as the project has it, and the full path of the file; for an accessory of the file that the project names, so of a .vac and not of its .x.</param>
public sealed class FoundFiles(IReadOnlyDictionary<string, string> places)
{
    /// <summary>Those of a project that was read.</summary>
    public static FoundFiles Of(Project project)
    {
        // Effects first: a model that has the same name in the list and in the project is the one of the project.
        var places = new Dictionary<string, string>(project.EffectFiles);
        foreach (var model in project.Models)
        {
            places[model.Source.File] = model.File;
        }

        foreach (var accessory in project.Accessories)
        {
            places[accessory.Source.File] = accessory.NamedFile;
        }

        var settings = project.Document.Settings;
        foreach (var (written, found) in new[] { (settings.SoundFile, project.SoundFile), (settings.Film.File, project.Film), (settings.Picture.File, project.Picture) })
        {
            if (found is not null)
            {
                places[written] = found;
            }
        }

        return new FoundFiles(places);
    }

    /// <summary>The found place, or null.</summary>
    internal string? Find(string written) => places.GetValueOrDefault(written);

    /// <summary>
    /// What the file of a project gets: the found place. When nothing was found, or MMD's file cannot hold that place, the same as before, with its bytes: a file that the program has found itself
    /// must not keep the project from being saved.
    /// </summary>
    internal Cp932Text Of(Cp932Text written) => Find(written) is { } found && found != written.Text && CanBeWritten(found) ? found : written;

    /// <summary>The found places that <see cref="Of(Cp932Text)"/> does not give for this project.</summary>
    internal string[] NotWritten(PmmDocument document) =>
    [
        .. document.Models.Select(m => m.File).Concat(document.Accessories.Select(a => a.File)).Concat([document.Settings.SoundFile, document.Settings.Film.File, document.Settings.Picture.File])
            .Where(written => Find(written) is { } found && found != Of(written).Text).Select(written => Find(written)!).Distinct(),
    ];

    /// <param name="most">How many bytes there is room for; a .emm has no limit.</param>
    internal static bool CanBeWritten(string place, int most = byte.MaxValue) => ((Cp932Text)place).ForProject(most).Text == place;

    /// <summary>The project with these places. The effects are no part of it.</summary>
    internal PmmDocument In(PmmDocument document)
    {
        if (document.Models.IsDefault || document.Accessories.IsDefault)
        {
            // The writer refuses it, and says why.
            return document;
        }

        var settings = document.Settings;
        return document with
        {
            Models = [.. document.Models.Select(m => m with { File = Of(m.File) })],
            Accessories = [.. document.Accessories.Select(a => a with { File = Of(a.File) })],
            Settings = settings with
            {
                SoundFile = Of(settings.SoundFile),
                Film = settings.Film with { File = Of(settings.Film.File) },
                Picture = settings.Picture with { File = Of(settings.Picture.File) },
            },
        };
    }
}

/// <summary>
/// Saves the project that is open, and its .emm beside it, see <see cref="SafeFile"/>. It remembers what the files were when they were opened or saved, so each project that is opened
/// has one of its own. For any thread; two saves at once go one after the other.
/// </summary>
/// <param name="mmdFolder">Of MikuMikuDance.exe: MME writes files below it from there. Null: then all have their whole path.</param>
public sealed class ProjectSaver(string? mmdFolder = null)
{
    /// <summary>What the version from before has behind its name. It is all that is left when the PC stopped just while Windows was changing the two.</summary>
    public const string BackupEnding = SafeFile.BackupEnding;

    /// <summary>A file that is there and cannot be read. None that can is the same.</summary>
    private const string Unreadable = "?";

    private readonly Lock _gate = new();

    /// <summary>What was in the files, by full path; null when there was none. Not their times: clocks jump, and other programs write the same again.</summary>
    private readonly Dictionary<string, string?> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The .emm of other projects that this one was saved over, as long as they could not be replaced: they never say anything about this one.</summary>
    private readonly HashSet<string> _foreign = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What is still to be said about restored work.</summary>
    private ImmutableArray<string> _restored = [];

    internal FileSteps Files { get; init; } = new();

    /// <summary>
    /// To be called just BEFORE a project is read, so that nothing can come between; and when the user wants to save over what another program wrote. For work that was brought back
    /// from an auto-save there is <see cref="Restored"/>. Never throws because of the file.
    /// </summary>
    public void Opened(string path)
    {
        path = Path.GetFullPath(path);
        lock (_gate)
        {
            foreach (var file in new[] { path, ListOf(path) })
            {
                _known[file] = StampIfReadable(file);
            }
        }
    }

    /// <summary>
    /// To be called instead of <see cref="Opened"/> for work that was brought back from an auto-save. The list of effects in the copy has the new numbers already, so what was changed in it is
    /// said by the first save that is complete.
    /// </summary>
    public void Restored(LostWork work)
    {
        lock (_gate)
        {
            _restored = [.. _restored.Union(work.Notes)];
            if (work.File is not null)
            {
                Opened(work.File);
            }
        }
    }

    /// <summary>
    /// For the user, to be shown before he saves over a file: what stands in it now and is not in the project, such as keys that could not be read, and that it has the old format.
    /// Empty for a place where the project does not come from, and after saving there once. The file is read for this, so ask only when it is to be saved.
    /// </summary>
    /// <param name="document">The project that is open, in any state.</param>
    public ImmutableArray<string> LostByOverwriting(string path, PmmDocument document)
    {
        path = Path.GetFullPath(path);
        lock (_gate)
        {
            if (!_known.ContainsKey(path))
            {
                return [];
            }
        }

        try
        {
            var bytes = Read(path);
            return bytes.AsSpan().StartsWith("Polygon Movie maker 0001"u8)
                ? [SaveTexts.OldFormat, .. document.Losses]
                : PmmReader.Read(new MemoryStream(bytes), _ => null).Losses;
        }
        catch (Exception error) when (error is FormatException || SafeFile.IsOfDisk(error))
        {
            // What is no project any more, or is gone: saving finds out.
            return [];
        }
    }

    /// <summary>
    /// Saves in MMD 9's format. First everything is made in memory; then the project gets its place, and after it the .emm, when that says something or there is one already. The old
    /// ones become "name.pmm.bak" and "name.emm.bak". What is on the disk already is not written again, so that its .bak stays the version from before.
    /// </summary>
    /// <param name="document">Stays as it is, also the places in it.</param>
    /// <param name="effects">With the numbers that the objects had when it was read; they are made those of the project as it is now. Null: the project has none.</param>
    public SaveResult Save(string path, PmmDocument document, EmmData? effects, FoundFiles files)
    {
        lock (_gate)
        {
            var result = SaveBoth(path, document, effects, files);
            if (result is { Done: true, Error: null })
            {
                result = result with { Notes = [.. _restored.Union(result.Notes)] };
                _restored = [];
            }

            return result;
        }
    }

    /// <summary>The list of effects that goes with a project.</summary>
    public static string ListOf(string path) => Path.ChangeExtension(path, ".emm");

    /// <summary>For the user, to be asked before <see cref="SaveList(string, string, EmmData)"/>: another program has changed the list since it was opened or saved. Null when it is as it was.</summary>
    public string? ListChangedOutside(string project)
    {
        var path = ListOf(Path.GetFullPath(project));
        lock (_gate)
        {
            return IsChanged(path, StampIfReadable(path)) ? SaveTexts.ChangedOutside(path) : null;
        }
    }

    /// <summary>
    /// The user writes the list of the project by itself. The one from before becomes the .bak, but as with <see cref="Save"/> only when it says something else. And the next <see cref="Save"/> knows that nobody else has written it. Of the project it knows as much as before.
    /// </summary>
    /// <param name="project">The file of the project.</param>
    /// <param name="file">The list as the user calls it, who can have another way to write its place.</param>
    /// <exception cref="EditException">It could not be written; why, for the user.</exception>
    public void SaveList(string project, string file, EmmData effects)
    {
        var path = ListOf(Path.GetFullPath(project));
        lock (_gate)
        {
            var (there, content) = ListAt(path);
            if (IsSaidBy(content, effects))
            {
                (_known[path], _) = (there, _foreign.Remove(path));
                return;
            }

            byte[] bytes = [];
            MotionFiles.Save(file, stream => stream.Write(bytes = ProjectFormat.Bytes(effects)), keepsBackup: true);
            if (StampIfReadable(path) is var now && now == StampOf(bytes))
            {
                _known[path] = now;
                _foreign.Remove(path);
            }
        }
    }

    private SaveResult SaveBoth(string path, PmmDocument document, EmmData? effects, FoundFiles files)
    {
        try
        {
            path = Path.GetFullPath(path);
            var listPath = ListOf(path);
            if (listPath.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                throw Speech.Ours(new IOException(SaveTexts.IsList));
            }

            SafeFile.CheckPlace(path, keepsBackup: true);
            var notes = new List<string>();
            var written = files.In(document);
            var bytes = ProjectFormat.Bytes(written);
            if (files.NotWritten(document) is { Length: > 0 } left)
            {
                notes.Add(SaveTexts.PlacesKept(Speech.Say("作品", "the project"), left));
            }

            var (oldList, oldBytes) = ListAt(listPath);
            var isOwn = _known.ContainsKey(path) && !_foreign.Contains(listPath);
            var list = ListFor(effects, document, files, oldList is not null, isOwn, listPath, notes);
            var listBytes = list is null || IsSaidBy(oldBytes, list) ? null : ProjectFormat.Bytes(list);
            if (StampIfReadable(path) == StampOf(bytes))
            {
                CheckList();
            }
            else
            {
                SafeFile.Replace(path, stream => stream.Write(bytes, 0, bytes.Length), stream =>
                {
                    ProjectFormat.Check(stream, bytes, written);

                    // As late as possible. Whatever comes after this is still in the .bak.
                    CheckUnchanged(path, StampOf(path));
                    CheckList();
                }, keepsBackup: true, Files);
            }

            _known[path] = StampOf(bytes);
            if (!isOwn)
            {
                _foreign.Add(listPath);
            }

            if (listBytes is not null)
            {
                return SaveList(listPath, listBytes, list!, effects is null, notes);
            }

            _foreign.Remove(listPath);
            if (oldList != Unreadable)
            {
                _known[listPath] = oldList;
            }

            return new SaveResult(true, null, [.. notes]);

            void CheckList()
            {
                if (listBytes is not null)
                {
                    CheckUnchanged(listPath, StampIfReadable(listPath));
                }
            }
        }
        catch (ChangedOutsideException error)
        {
            return new SaveResult(false, SaveTexts.ChangedOutside(error.Path), []) { IsChangedOutside = true };
        }
        catch (WriteException error)
        {
            return new SaveResult(false, Speech.Details(error.Message), []);
        }
        catch (Exception error) when (IsExpected(error))
        {
            return new SaveResult(false, SaveTexts.NotSaved(path, error, File.Exists(path)), []);
        }
    }

    /// <param name="isOfAnother">Whether it takes the place of a list that says nothing about this project.</param>
    private SaveResult SaveList(string path, byte[] bytes, EmmData list, bool isOfAnother, List<string> notes)
    {
        try
        {
            SafeFile.Replace(path, stream => stream.Write(bytes, 0, bytes.Length), stream => ProjectFormat.Check(stream, bytes, list), keepsBackup: true, Files);
            _known[path] = StampOf(bytes);
            _foreign.Remove(path);
            if (isOfAnother)
            {
                notes.Add(SaveTexts.ListOfAnother(path + SafeFile.BackupEnding));
            }

            return new SaveResult(true, null, [.. notes]);
        }
        catch (Exception error) when (IsExpected(error))
        {
            // The notes are about the list as it is not there now. The next try has them again.
            return new SaveResult(true, SaveTexts.EffectsNotSaved(path, error), []) { ListReason = SaveTexts.Reason(error, path) };
        }
    }

    /// <summary>Whether the list has nothing to change, however a hand has written it.</summary>
    private static bool IsSaidBy(byte[]? file, EmmData list)
    {
        try
        {
            return file is not null && EffectNumbers.AreSame(list, EmmReader.Read(new MemoryStream(file)));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>What the .emm is to be; null when it stays as it is, or there is to be none.</summary>
    private EmmData? ListFor(EmmData? effects, PmmDocument document, FoundFiles files, bool isThere, bool isOwn, string path, List<string> notes)
    {
        if (effects is null)
        {
            if (!isThere)
            {
                return null;
            }

            if (isOwn)
            {
                // It could not be read, or somebody has made it since.
                notes.Add(SaveTexts.ListNotRead(path));
                return null;
            }

            // The user saves over another project, whose effects must not get to this one.
            effects = new EmmData { Version = 3, Objects = [], Tabs = [new EmmTab(EmmTab.MainName, "", null, [])], Warnings = [] };
        }

        var list = EffectNumbers.For(effects, document, files, mmdFolder, notes);
        return isThere || list.Tabs is not [{ Default: null, Entries: [] }] || list.Unknown.Length > 0 ? list : null;
    }

    private void CheckUnchanged(string path, string? now)
    {
        if (IsChanged(path, now))
        {
            throw new ChangedOutsideException(path);
        }
    }

    /// <summary>What is gone cannot be lost by writing there. What cannot be read now cannot be replaced either.</summary>
    private bool IsChanged(string path, string? now) => now is not (null or Unreadable) && _known.TryGetValue(path, out var before) && now != before;

    private static bool IsExpected(Exception error) => SafeFile.IsOfDisk(error) || error is ArgumentException or NotSupportedException;


    /// <summary>What stands there now; no bytes when it cannot be read.</summary>
    private static (string? Stamp, byte[]? Bytes) ListAt(string path)
    {
        try
        {
            var bytes = Read(path);
            return (StampOf(bytes), bytes);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, null);
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            return (Unreadable, null);
        }
    }

    private static string StampOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static string? StampOf(string path)
    {
        try
        {
            return StampOf(Read(path));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string? StampIfReadable(string path)
    {
        try
        {
            return StampOf(path);
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            return Unreadable;
        }
    }

    private static byte[] Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new MemoryStream();
        file.CopyTo(bytes);
        return bytes.ToArray();
    }

    private sealed class ChangedOutsideException(string path) : Exception
    {
        public string Path { get; } = path;
    }
}
