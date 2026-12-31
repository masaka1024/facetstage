using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>Work that a program could not save before it ended.</summary>
/// <param name="File">The project itself; null when it never had a name, or that is not known.</param>
/// <param name="SavedAs">The PMM to be opened instead, with its .emm beside it. The files in it are to be looked for from <paramref name="File"/>.</param>
/// <param name="Time">When it was written, by the clock of the PC then.</param>
public sealed record LostWork(string? File, string SavedAs, DateTime Time)
{
    /// <summary>For the user: what was changed in the list of effects because the numbers of the objects are others now. <see cref="ProjectSaver.Restored"/> says it when the work is saved.</summary>
    public ImmutableArray<string> Notes { get; init; } = [];

    /// <summary>Whether models were changed too, which a file beside it has: see <see cref="ModelDrafts.Restored"/>.</summary>
    public bool HadDrafts { get; init; }
}

/// <summary>
/// Keeps a copy of what is not saved yet, away from the project itself, which it never touches. Everything here can be called by the thread of the window: only <see cref="Dispose"/>
/// and <see cref="Find"/> wait for the disk. What is to go goes a moment later in the thread that writes; when another program holds it just then, it is tried again.
/// <para>
/// Each program has a folder of its own below the given one, and holds a file in it open. So the others see that it runs, and leave its folder alone; Windows closes the file however
/// the program ends. For each project there is a note "3.json", which names the last whole copy "3-7.pmm", with "3-7.emm" and "3-7.models" beside it when it has effects and changed models: a new copy has another name, and the old one goes when the note is changed.
/// </para>
/// </summary>
/// <param name="folder">Need not exist.</param>
/// <param name="every">So long after the first change that is in no copy the next one is written.</param>
/// <param name="clock">With the one of the system everything is written in a thread of its own, see <see cref="OwnTimers"/>; any other brings its own timers.</param>
/// <param name="mmdFolder">As for <see cref="ProjectSaver"/>; a project that is offered can say another one.</param>
public sealed class AutoSave(string folder, TimeSpan every, TimeProvider clock, string? mmdFolder = null) : IDisposable
{
    private const string LockName = "running.lock", NoteEnding = ".json", ProjectEnding = ".pmm", EffectsEnding = ".emm";

    private readonly string _folder = Path.GetFullPath(folder);
    private readonly string _own = Path.Combine(Path.GetFullPath(folder), Guid.NewGuid().ToString("N"));

    /// <summary>For the fields and the items. Held for moments only.</summary>
    private readonly Lock _gate = new();

    /// <summary>Held while something is written. Never asked for within <see cref="_gate"/>.</summary>
    private readonly Lock _writing = new();

    private readonly Dictionary<string, Item> _items = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The copies that are to go, up to this one of a project, in a folder here.</summary>
    private readonly HashSet<(string Place, int Number, int Last)> _leaving = [];

    /// <summary>Those for <see cref="TimeProvider.System"/>.</summary>
    private readonly OwnTimers _ownTimers = new();

    /// <summary>So long before a copy is written <see cref="Coming"/> says so.</summary>
    private static readonly TimeSpan Before = TimeSpan.FromSeconds(1);

    private ITimer? _timer, _broom;
    private bool _isWaiting, _isAnnounced, _isDisposed;
    private int _count;
    private FileStream? _lock;

    internal FileSteps Files { get; init; } = new();

    /// <summary>
    /// A copy is written in a moment, not because of <see cref="WriteNow"/> but by the clock: what is offered until then is in it. Comes from the thread of the timer, which must not be held up.
    /// </summary>
    public event Action? Coming;

    /// <summary>For the user: why the last copy could not be written; null when all is well. It is tried again.</summary>
    public Wording? Problem
    {
        get
        {
            lock (_gate)
            {
                return _items.Values.Select(i => i.Problem).FirstOrDefault(p => p is not null);
            }
        }
    }

    /// <summary>
    /// What is open now and not saved. To be called after each change while <see cref="EditSession.IsChanged"/>, as often as it likes: it only remembers it. What it has already is no change.
    /// When the user has undone all, so that <see cref="EditSession.IsChanged"/> is false again, call <see cref="Forget"/> instead: else the copy stays, and the next start offers work that
    /// nobody has lost.
    /// </summary>
    /// <param name="file">The project; null when it has no name yet.</param>
    /// <param name="mmd">The folder of MMD for this very project; null for that of all.</param>
    /// <param name="drafts">What is changed of its models; null for nothing.</param>
    public void Offer(string? file, PmmDocument document, EmmData? effects, string? mmd = null, ImmutableDictionary<int, ModelDraft>? drafts = null)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            if (!_items.TryGetValue(file ?? "", out var item))
            {
                _items.Add(file ?? "", item = new Item(file, ++_count));
            }

            if (ReferenceEquals(item.Document, document) && ReferenceEquals(item.Effects, effects) && ReferenceEquals(item.Drafts, drafts))
            {
                return;
            }

            (item.Document, item.Effects, item.MmdFolder, item.Drafts, item.IsNew) = (document, effects, mmd ?? mmdFolder, drafts, true);
            Wait();
        }
    }

    /// <summary>
    /// It was saved, is again as it was saved after undoing, or the user does not want it: its copy goes, also one that is just being written. Does not wait for that. Copies of other
    /// programs stay, see <see cref="Discard"/>.
    /// </summary>
    public void Forget(string? file)
    {
        lock (_gate)
        {
            if (_items.Remove(file ?? "", out var item))
            {
                item.IsForgotten = true;
                Leave((_own, item.Number, int.MaxValue));
            }
        }
    }

    /// <summary>
    /// What programs that no longer run have left, the latest first. Looks into each file; what cannot be read is not among them, and stays where it is. Only a folder in which there
    /// never was a copy is cleared away, after a day: one that another program is just making is empty too.
    /// </summary>
    public ImmutableArray<LostWork> Find()
    {
        Sweep();
        var found = new List<LostWork>();
        foreach (var place in Entries(_folder, Directory.GetDirectories))
        {
            if (!place.Equals(_own, StringComparison.OrdinalIgnoreCase) && !IsRunning(place))
            {
                found.AddRange(FindIn(place));
                if (clock.GetUtcNow() - Directory.GetLastWriteTimeUtc(place) > TimeSpan.FromDays(1))
                {
                    RemoveIfEmpty(place);
                }
            }
        }

        lock (_gate)
        {
            return [.. found.Where(w => !_leaving.Any(l => Holds(l, w.SavedAs))).OrderByDescending(w => w.Time)];
        }
    }

    /// <summary>
    /// Removes what <see cref="Find"/> has found, and the copies before it: the user has saved it after it was brought back, or does not want it. Does not wait for that. A later copy that
    /// could not be read when it was looked for stays, to be found the next time. Nothing else is ever removed by this.
    /// </summary>
    public void Discard(LostWork work)
    {
        if (NumberOf(work.SavedAs) is not var (number, copy) || Path.GetDirectoryName(work.SavedAs) is not { } place
            || !_folder.Equals(Path.GetDirectoryName(place), StringComparison.OrdinalIgnoreCase) || place.Equals(_own, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        lock (_gate)
        {
            Leave((place, number, copy));
        }
    }

    /// <summary>
    /// Writes what was offered and is in no copy yet, without waiting for the time: Windows is about to end the program. Returns when it is on the disk; when it could not be written
    /// <see cref="Problem"/> says why.
    /// </summary>
    public void WriteNow() => WriteAll();

    /// <summary>Waits for a copy that is being written, and lets go of the folder. What was not forgotten stays, and the next program finds it. Call it last.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _timer?.Dispose();
            _broom?.Dispose();
        }

        lock (_writing)
        {
            Sweep();
            _lock?.Dispose();
            _lock = null;
            RemoveIfEmpty(_own);
        }

        // Within neither lock: what rings just now may still ask for them.
        _ownTimers.Dispose();
    }

    private TimeProvider Timers => clock == TimeProvider.System ? _ownTimers : clock;

    private void Wait()
    {
        if (!_isWaiting && !_isDisposed)
        {
            _isWaiting = true;
            _timer ??= Timers.CreateTimer(static me => ((AutoSave)me!).Ring(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(Announces ? every - Before : every, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Where copies come all the time nobody has to know before.</summary>
    private bool Announces => Coming is not null && every > Before;

    private void Ring()
    {
        bool isComing;
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            isComing = _isAnnounced = Announces && !_isAnnounced;
            if (isComing)
            {
                _timer!.Change(Before, Timeout.InfiniteTimeSpan);
            }
        }

        if (isComing)
        {
            Coming!();
        }
        else
        {
            WriteAll();
        }
    }

    /// <summary>Within <see cref="_gate"/>.</summary>
    private void Leave((string Place, int Number, int Last) copies)
    {
        _leaving.Add(copies);
        SweepIn(TimeSpan.Zero);
    }

    private void SweepIn(TimeSpan time)
    {
        if (!_isDisposed)
        {
            _broom ??= Timers.CreateTimer(static me => ((AutoSave)me!).Sweep(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _broom.Change(time, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Clears away what is to go. What cannot go now is tried again with the next copy, after a while and at the end.</summary>
    private void Sweep()
    {
        lock (_writing)
        {
            (string Place, int Number, int Last)[] leaving;
            lock (_gate)
            {
                leaving = [.. _leaving];
            }

            foreach (var copies in leaving)
            {
                // A program that has it now is not to be disturbed, whoever asks.
                var isOwn = copies.Place.Equals(_own, StringComparison.OrdinalIgnoreCase);
                var isDone = false;
                try
                {
                    isDone = !Directory.Exists(copies.Place) || (!isOwn && IsRunning(copies.Place)) || Delete(copies.Place, copies.Number, copies.Last);
                    if (!isOwn)
                    {
                        RemoveIfEmpty(copies.Place);
                    }
                }
                catch (Exception)
                {
                    // Whatever it is, a copy too many is no reason to end the program, see WriteAll.
                }

                lock (_gate)
                {
                    if (isDone)
                    {
                        _leaving.Remove(copies);
                    }
                    else
                    {
                        SweepIn(every);
                    }
                }
            }
        }
    }

    private static bool Holds((string Place, int Number, int Last) copies, string file) =>
        copies.Place.Equals(Path.GetDirectoryName(file), StringComparison.OrdinalIgnoreCase) && NumberOf(file) is var (number, copy) && number == copies.Number && copy <= copies.Last;

    /// <summary>Mostly in a thread of the timer, where an error would end the program.</summary>
    private void WriteAll()
    {
        lock (_writing)
        {
            Item[] items;
            lock (_gate)
            {
                _isWaiting = false;
                items = _isDisposed ? [] : [.. _items.Values.Where(i => i.IsNew)];
                Array.ForEach(items, i => i.IsNew = false);
            }

            foreach (var item in items)
            {
                Wording? problem = null;
                try
                {
                    Write(item);
                }
                catch (Exception error)
                {
                    // Whatever it is, the user can go on and save.
                    problem = Wording.Of(() => SaveTexts.AutoSaveFailed(error));
                }

                lock (_gate)
                {
                    item.Problem = problem;
                    if (problem is not null && !item.IsForgotten)
                    {
                        item.IsNew = true;
                        Wait();
                    }
                }
            }

            Sweep();
        }
    }

    private void Write(Item item)
    {
        PmmDocument document;
        EmmData? effects;
        string? mmd;
        ImmutableDictionary<int, ModelDraft>? drafts;
        lock (_gate)
        {
            (document, effects, mmd, drafts) = (item.Document!, item.Effects, item.MmdFolder, item.Drafts);
            if (item.IsForgotten)
            {
                return;
            }
        }

        var bytes = ProjectFormat.Bytes(document);

        // Whoever opens the copy goes by the numbers. What was changed for that nobody can see afterwards, so it goes with the copy, see LostWork.Notes.
        var notes = new List<string>();
        effects = effects is null ? null : EffectNumbers.For(effects, document, new FoundFiles(new Dictionary<string, string>()), mmd, notes);
        var list = effects is null ? null : ProjectFormat.Bytes(effects);
        var models = drafts is { IsEmpty: false } ? ModelDrafts.Bytes(document, drafts) : null;
        if (_lock is null)
        {
            Directory.CreateDirectory(_own);
            _lock = new FileStream(Path.Combine(_own, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }

        var name = $"{item.Number}-{++item.Copies}";
        var path = Path.Combine(_own, name);
        if (effects is not null)
        {
            SafeFile.Replace(path + EffectsEnding, stream => stream.Write(list!, 0, list!.Length), stream => ProjectFormat.Check(stream, list!, effects), keepsBackup: false, Files);
        }

        if (models is not null)
        {
            SafeFile.Replace(path + ModelDrafts.Ending, stream => stream.Write(models, 0, models.Length), stream => ModelDrafts.Check(stream, models), keepsBackup: false, Files);
        }

        // The last one: whatever has it has all the others.
        SafeFile.Replace(path + ProjectEnding, stream => stream.Write(bytes, 0, bytes.Length), stream => ProjectFormat.Check(stream, bytes, document), keepsBackup: false, Files);
        var note = JsonSerializer.SerializeToUtf8Bytes(new Note(item.File, name + ProjectEnding, clock.GetUtcNow(), [.. notes], models is not null), NoteOptions);
        SafeFile.Replace(Path.Combine(_own, item.Number + NoteEnding), stream => stream.Write(note, 0, note.Length), _ => { }, keepsBackup: false, Files);
        if (!Delete(_own, item.Number, item.Copies - 1))
        {
            // Perhaps nothing is changed any more, so that no other copy comes to take them away.
            lock (_gate)
            {
                Leave((_own, item.Number, item.Copies - 1));
            }
        }
    }

    private static readonly JsonSerializerOptions NoteOptions = new(JsonSerializerDefaults.Web);

    /// <param name="Pmm">Its name, in the same folder.</param>
    /// <param name="Notes">Null in one of a program that knew none.</param>
    /// <param name="Models">See <see cref="LostWork.HadDrafts"/>.</param>
    private sealed record Note(string? File, string? Pmm, DateTimeOffset Time, string?[]? Notes = null, bool Models = false);

    /// <summary>The copies of one project up to this one. The note about them goes last, and only when no later copy needs it: without it a copy counts too, only its project is not known.</summary>
    /// <remarks>The beginnings of copies that failed go too, of any project. Only while nothing is written there.</remarks>
    /// <returns>Whether nothing of them is left.</returns>
    private bool Delete(string place, int number, int last)
    {
        var copies = Entries(place, Directory.GetFiles).Where(f => NumberOf(f)?.Number == number || SafeFile.IsTemporary(Path.GetFileName(f))).ToList();

        // The list of a later copy that never came is no copy.
        var later = copies.Where(f => NumberOf(f)?.Copy > last && File.Exists(Path.ChangeExtension(f, ProjectEnding))).ToHashSet();
        foreach (var file in copies.Where(f => !later.Contains(f)))
        {
            SafeFile.Discard(file, Files);
        }

        if (copies.Any(f => !later.Contains(f) && File.Exists(f)))
        {
            return false;
        }

        if (later.Count > 0)
        {
            return true;
        }

        var note = Path.Combine(place, number + NoteEnding);
        SafeFile.Discard(note, Files);
        return !File.Exists(note);
    }

    /// <summary>The numbers of the project and of the copy, when the file is one: "3-7.pmm", "3-7.emm" or "3-7.models".</summary>
    private static (int Number, int Copy)? NumberOf(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var dash = name.IndexOf('-');
        return Path.GetExtension(file) is ProjectEnding or EffectsEnding or ModelDrafts.Ending && dash > 0 && int.TryParse(name.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && int.TryParse(name.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var copy) ? (number, copy) : null;
    }

    private static IEnumerable<LostWork> FindIn(string place)
    {
        var copies = Entries(place, Directory.GetFiles).Where(f => Path.GetExtension(f) == ProjectEnding && NumberOf(f) is not null);
        foreach (var project in copies.GroupBy(f => NumberOf(f)!.Value.Number))
        {
            // The latest that can be read, whatever the note names: the program can have ended before it was changed.
            if (project.OrderByDescending(f => NumberOf(f)!.Value.Copy).FirstOrDefault(IsProject) is { } latest)
            {
                // A note that is not about these copies says nothing about their project either.
                var note = ReadNote(Path.Combine(place, project.Key + NoteEnding));
                note = note?.Pmm is { } named && Path.GetFileName(named) == named && NumberOf(named)?.Number == project.Key ? note : null;
                var isNamed = Path.GetFileName(latest).Equals(note?.Pmm, StringComparison.OrdinalIgnoreCase);
                yield return new LostWork(note?.File, latest, isNamed ? note!.Time.LocalDateTime : WrittenAt(latest))
                {
                    // Those of the copy before are better than none: the next one is only minutes younger.
                    Notes = [.. (note?.Notes ?? []).OfType<string>()], HadDrafts = isNamed && note!.Models,
                };
            }
        }
    }

    private static DateTime WrittenAt(string file) => File.GetLastWriteTime(file);

    private static Note? ReadNote(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<Note>(File.ReadAllBytes(file), NoteOptions);
        }
        catch (Exception error) when (error is JsonException || SafeFile.IsOfDisk(error))
        {
            return null;
        }
    }

    private static bool IsProject(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            PmmReader.Read(stream, _ => null);
            return true;
        }
        catch (Exception error) when (error is FormatException || SafeFile.IsOfDisk(error))
        {
            return false;
        }
    }

    /// <summary>Whether the program that this folder belongs to is still there. Several can ask at once.</summary>
    private static bool IsRunning(string place)
    {
        try
        {
            using var file = new FileStream(Path.Combine(place, LockName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            return true;
        }
    }

    private static string[] Entries(string place, Func<string, string[]> list)
    {
        try
        {
            return list(place);
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            return [];
        }
    }

    /// <summary>Its lock can have stayed when the PC stopped, and the beginning of a copy.</summary>
    private void RemoveIfEmpty(string place)
    {
        try
        {
            if (Directory.Exists(place) && Directory.GetFileSystemEntries(place).Select(f => Path.GetFileName(f)).ToArray() is var names && names.All(n => n == LockName || SafeFile.IsTemporary(n)))
            {
                Array.ForEach(names, n => Files.Delete(Path.Combine(place, n)));
                Directory.Delete(place);
            }
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
        }
    }

    private sealed class Item(string? file, int number)
    {
        public string? File { get; } = file;

        /// <summary>Of its files. None is used twice.</summary>
        public int Number { get; } = number;

        public PmmDocument? Document { get; set; }
        public EmmData? Effects { get; set; }
        public string? MmdFolder { get; set; }
        public ImmutableDictionary<int, ModelDraft>? Drafts { get; set; }

        /// <summary>Whether it is in no copy yet.</summary>
        public bool IsNew { get; set; }

        public bool IsForgotten { get; set; }
        public Wording? Problem { get; set; }

        /// <summary>Written so far, for their names. Only for whoever writes.</summary>
        public int Copies { get; set; }
    }
}
