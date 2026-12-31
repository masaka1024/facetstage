using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using PmmWriter = FacetStage.Formats.PmmWriter;

namespace FacetStage.Tests;

/// <summary>
/// Any edits in any order, with undo, redo, saving and reading again in between. What has to come out is kept beside the session and not asked of it. All that is by chance comes from the seed, so that
/// the same seed does the same again.
/// </summary>
internal sealed partial class RoundTrip : IDisposable
{
    private const int MostModels = 5, MostAccessories = 5, StepsTold = 25;

    /// <summary>What nobody would make by hand, and what only makes the test slow.</summary>
    private const int MostKeys = 4000;

    /// <summary>See <see cref="AssertNotThere"/>.</summary>
    private const string NoSuchName = "copy and paste: ここには、コピーしたキーと同じ名前の物がない";

    /// <summary>Beginnings of all that may be refused here. Any other refusal is a fault, or is to be added when it is right.</summary>
    private static readonly string[] Known =
    [
        "copy and paste: 貼り付ける先のボーンを、1つだけ", "copy and paste: コピーしたキーの中に、ここへ貼り付けられる", "copy and paste: カメラ編でコピーしたキーは、モデルには",
        "copy and paste: モデルからコピーしたキーは、カメラ編では", NoSuchName, "outer parent: 外部親には、別のモデルのボーンを", "outer parent: モデル全体（ルート）には、位置と角度の",
        "pose from a file: このモデルに、同じ名前の物が1つも", "motion of a model: このモデルに、同じ名前の物が1つも",
    ];

    /// <summary>The last frame of MMD, of whatever brings keys behind it.</summary>
    private const string TooFar = "フレーム 600,000 より後";

    private readonly int _seed;
    private readonly Random _random;
    private readonly TempFolder _folder = new();
    private readonly Dictionary<string, ModelData> _files;
    private readonly string[] _accessories, _sounds;

    /// <summary>Of a window that has the project: saves there, and says what has to be in the file then.</summary>
    private readonly Func<PmmDocument>? _save;
    private readonly List<string> _told = [];
    private readonly Dictionary<string, int> _changes = [], _drags = [], _refusals = [];
    private readonly Stack<State> _undo = new(), _redo = new();
    private readonly int _weights = Operations.Sum(o => o.Weight);
    private ProjectSaver _saver = new();
    private EditSession _session;
    private PmmDocument _first;
    private State _now;
    private int _saves, _undone, _refused;

    /// <param name="files">The models that can come, by the files that the project names.</param>
    public RoundTrip(int seed, PmmDocument document, Dictionary<string, ModelData> files)
    {
        (_seed, _random, _first, _files, File) = (seed, new Random(seed), document, files, Path.Combine(_folder.Path, "作品.pmm"));
        (_accessories, _sounds) = ([@"C:\物\0.x", @"C:\物\1.x", @"C:\物\2.vac"], [@"C:\曲.wav", @"C:\音\歌.wav"]);
        var (given, owner) = FirstEffects(document);
        var effects = EmmOf(document, given, owner);
        _session = new EditSession(document, effects);
        _now = new State(document, effects, given, owner, PrintOf(document));
        _saver.Opened(File);
    }

    /// <summary>With the session of a window, whose project was written with <see cref="FirstList"/>. All files have to be there.</summary>
    /// <param name="save">Saves there, and gives what has to be in the file then.</param>
    public RoundTrip(int seed, string file, EditSession session, Dictionary<string, ModelData> files, string[] accessories, string[] sounds, Func<PmmDocument> save)
    {
        (_seed, _random, _files, File, _session, _first, _accessories, _sounds, _save) = (seed, new Random(seed), files, file, session, session.Document, accessories, sounds, save);
        var (given, owner) = FirstEffects(_first);
        _now = new State(_first, session.Effects, given, owner, PrintOf(_first));
        CheckEffects(session.Effects);
    }

    /// <summary>Every object of a project with an effect of its own, and a target that belongs to one of them.</summary>
    public static EmmData FirstList(PmmDocument document) => FirstEffects(document) is var (given, owner) ? EmmOf(document, given, owner) : throw new InvalidOperationException();

    private static (ImmutableDictionary<(bool, int), string> Given, (bool, int)? Owner) FirstEffects(PmmDocument document) =>
        (document.Models.Select(m => (false, m.Number)).Concat(document.Accessories.Select(a => (true, a.Number))).ToImmutableDictionary(o => o, o => $"first{(o.Item1 ? "A" : "M")}{o.Item2}.fx"),
            document.Models.IsEmpty ? null : (false, document.Models[^1].Number));

    /// <summary>What the project has to be after a step.</summary>
    /// <param name="Given">The effect of each object, by whether it is an accessory and its number.</param>
    /// <param name="Owner">Whose effect has the target "Map".</param>
    /// <param name="Print">Of the file that it gives: the object alone could be the same and have other keys in it.</param>
    private sealed record State(PmmDocument Document, EmmData? Effects, ImmutableDictionary<(bool IsAccessory, int Number), string> Given, (bool IsAccessory, int Number)? Owner, string Print)
    {
        /// <summary>What is changed of the models themselves.</summary>
        public ImmutableDictionary<int, ModelDraft> Drafts { get; init; } = ImmutableDictionary<int, ModelDraft>.Empty;
    }

    private string File { get; }

    private PmmDocument Document => _session.Document;

    public void Dispose() => _folder.Dispose();

    /// <summary>Does so many steps and looks at the project after each. In the end all is undone.</summary>
    /// <param name="on">Does each on the thread of the window, and waits there until that has it. Null: at once.</param>
    public void Run(int steps, Action<Action>? on = null)
    {
        var clock = Stopwatch.StartNew();
        for (var step = 0; step < steps; step++)
        {
            try
            {
                if (on is null)
                {
                    Step(step, step >= steps * 3 / 4);
                }
                else
                {
                    on(() => Step(step));
                    Assert.Same(_now.Document, Document);
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Assert.Fail($"Seed {_seed}, step {step}. The last steps:{Environment.NewLine}{string.Join(Environment.NewLine, _told.TakeLast(StepsTold))}{Environment.NewLine}{error}");
            }
        }

        // All the way back, whatever is left.
        while (_undo.Count > 0)
        {
            if (on is null)
            {
                Undo();
            }
            else
            {
                on(Undo);
            }
        }

        Assert.False(on is null && _session.Undo());
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"Seed {_seed}: {steps} steps in {clock.Elapsed.TotalSeconds:F1} s, {_changes.Values.Sum()} changes, {_undone} undone or done again, {_refused} refused, {_saves} saved and read. "
            + string.Join(", ", Operations.Select(o => $"{o.Name} {_changes.GetValueOrDefault(o.Name)}")));
        TestContext.Current.TestOutputHelper!.WriteLine("In drags: " + string.Join(", ", Operations.Where(o => o.IsDrag).Select(o => $"{o.Name} {_drags.GetValueOrDefault(o.Name)}"))
            + $"{Environment.NewLine}Refused: " + string.Join($"{Environment.NewLine}  ", _refusals.OrderByDescending(r => r.Value).Select(r => $"{r.Value} {r.Key}").Prepend("")));
        if (on is not null)
        {
            // Too few steps for all of them.
            return;
        }

        Assert.True(Operations.All(o => _changes.ContainsKey(o.Name)), "Never changed anything: " + string.Join(", ", Operations.Where(o => !_changes.ContainsKey(o.Name)).Select(o => o.Name)));
        Assert.True(Operations.All(o => !o.IsDrag || _drags.ContainsKey(o.Name)),
            "Never changed anything in a drag: " + string.Join(", ", Operations.Where(o => o.IsDrag && !_drags.ContainsKey(o.Name)).Select(o => o.Name)));
    }

    /// <param name="isNearEnd">Then what never changed anything so far comes more often: with this many kinds of edits, chance alone leaves a rare one out now and then.</param>
    private void Step(int step, bool isNearEnd = false)
    {
        switch (_random.Next(100))
        {
            case < 12:
                Tell(step, "undo");
                Undo();
                break;
            case < 21:
                Tell(step, "redo");
                Redo();
                break;
            case < 22:
                Tell(step, "back to the beginning and forth again");
                var count = _undo.Count;
                while (_undo.Count > 0)
                {
                    Undo();
                }

                for (; count > 0; count--)
                {
                    Redo();
                }

                break;
            case < 25:
                Tell(step, "save");
                SaveAndRead();
                break;
            default:
                if (KeysOf(Document) > MostKeys)
                {
                    Tell(step, "delete most keys");
                    var place = _random.Next(-1, Document.Models.Length);
                    Go(edit => edit.WorkOn(place < 0 ? null : place));
                    Select(d => KeySelection.Keys(d, [.. EditRules.TracksShown(d).Where(_ => _random.Next(8) != 0)], 0, int.MaxValue, SelectMode.Add));
                    Edit("delete", KeyEdits.Delete);
                    break;
                }

                Operation[] missing = isNearEnd ? [.. Operations.Where(o => !_changes.ContainsKey(o.Name) || (o.IsDrag && !_drags.ContainsKey(o.Name)))] : [];
                if (missing.Length > 0 && OneIn(2))
                {
                    Do(step, missing[_random.Next(missing.Length)]);
                    break;
                }

                var roll = _random.Next(_weights);
                Do(step, Operations.First(o => (roll -= o.Weight) < 0));
                break;
        }

        Assert.Empty(PmmCheck.Added(_first, Document));
        EditProjects.IsWhole(Document, "", int.MaxValue);
        CheckEffects(_session.Effects);
        CheckDrafts();
    }

    private void Do(int step, Operation operation)
    {
        if (!operation.Selects && OneIn(3))
        {
            // Most of them are for what is selected.
            Tell(step, "select some of what is shown");
            TrackRef[] tracks = [.. EditRules.TracksShown(Document).Where(_ => OneIn(2))];
            Select(d => KeySelection.Keys(d, tracks, 0, 60, SelectMode.Add));
        }

        Tell(step, operation.Name);
        var before = Document;
        try
        {
            if (operation.Goes is { } goes)
            {
                Go(goes(this));
            }
            else if (operation.Drafts is { } drafts)
            {
                if (drafts(this) is { } change)
                {
                    EditModel(operation.Name, change);
                }
            }
            else if (operation.Selects)
            {
                if (operation.Make(this) is { } change)
                {
                    Select(change);
                }
            }
            else if (operation.IsDrag && _random.Next(3) == 0)
            {
                Drag(operation);
            }
            else if (operation.Make(this) is { } change)
            {
                Edit(operation.Name, change);
            }
        }
        catch (EditException refused)
        {
            Tell(step, "   refused: " + refused.Message);
            Refused(operation, before, refused);
        }

        if (!ReferenceEquals(before, Document))
        {
            _changes[operation.Name] = _changes.GetValueOrDefault(operation.Name) + 1;
            if (operation.IsSaved)
            {
                SaveAndRead();
            }
        }
    }

    /// <summary>What the user wants is not to be had, that is all right; but an edit that would leave something that leads nowhere is a fault of its own, though the session does not let it through.</summary>
    private void Refused(Operation operation, PmmDocument before, EditException refused)
    {
        _refused++;
        var what = $"{operation.Name}: {refused.Message.Split('\n')[0].Trim()}";
        _refusals[what] = _refusals.GetValueOrDefault(what) + 1;
        Assert.Same(before, Document);
        Assert.DoesNotContain("正しくない所", refused.Message);
        Assert.True(Known.Any(known => what.StartsWith(known, StringComparison.Ordinal)) || what.Contains(TooFar), "Refused for a reason that is not known: " + what);
        if (what.StartsWith(NoSuchName, StringComparison.Ordinal))
        {
            AssertNotThere(before, refused.Message);
        }
    }

    /// <summary>It is right only when nothing with one of the copied names is here, or several are.</summary>
    private static void AssertNotThere(PmmDocument document, string message)
    {
        var names = message[(message.IndexOf('（') + 1)..message.LastIndexOf('）')].Split('、');
        var model = document.View.IsEditingCamera ? null : document.Models[document.View.SelectedModel];
        string[] here = [.. model is null ? document.Accessories.Select(a => a.Name.Text) : model.BoneNames.Concat(model.MorphNames).Select(name => name.Text)];
        Assert.DoesNotContain(names, name => here.Count(its => its == name) == 1);
    }

    /// <summary>One step of the user.</summary>
    private void Edit(string name, Func<PmmDocument, PmmDocument> change)
    {
        var before = _now;
        _session.Do(name, (ProjectContent content) => ModelEdits.Do(content, change));
        Took(before);
    }

    /// <summary>One step for a model itself. Unless the project gets another file for it, that is no change to be saved, and a .pmm would be the same.</summary>
    private void EditModel(string name, Func<ProjectContent, ProjectContent> change)
    {
        var (before, edits, files) = (_now, _session.Edits, FilesOf(Document));
        _session.Do(name, change);
        if (ReferenceEquals(before.Document, Document))
        {
            return;
        }

        _undo.Push(before);
        _redo.Clear();
        Now(before.Given, before.Owner);
        var isOnlyBeside = files.SequenceEqual(FilesOf(Document));
        Assert.Equal(isOnlyBeside, edits == _session.Edits);
        if (isOnlyBeside)
        {
            Assert.Equal(before.Print, _now.Print);
        }

        static IEnumerable<string> FilesOf(PmmDocument document) => [.. document.Models.Select(m => m.File.Text)];
    }

    /// <summary>What a model is with its changes, and that none belongs to a model that has gone.</summary>
    private void CheckDrafts()
    {
        Assert.Same(_now.Drafts, _session.Content.Drafts);
        Assert.All(_session.Content.Drafts, draft => Assert.Contains(Document.Models, m => m.Number == draft.Key));
        foreach (var model in Document.Models.Where(m => m.Data is not null))
        {
            var draft = _session.Content.Drafts.GetValueOrDefault(model.Number);
            Assert.Equal(draft is null, ReferenceEquals(model.Data, model.Data!.Original));
            Assert.True(draft?.Names is null || EnglishNames.Of(model.Data).Equals(draft.Names));
            Assert.Same(model.Data.Original.RigidBodies, model.Data.RigidBodies);
        }
    }

    /// <summary>What the session has now is new, unless nothing changed.</summary>
    private void Took(State before)
    {
        if (ReferenceEquals(before.Document, Document) && ReferenceEquals(before.Effects, _session.Effects))
        {
            return;
        }

        _undo.Push(before);
        _redo.Clear();
        Now(before.Given, before.Owner);
        Assert.True(_session.IsChanged);
    }

    /// <summary>Several edits of the same kind are one step, and each is one of the project at the beginning.</summary>
    private void Drag(Operation operation)
    {
        var before = _now;
        using (_session.BeginGesture("drag " + operation.Name))
        {
            for (var i = _random.Next(1, 5); i > 0; i--)
            {
                if (operation.Make(this) is not { } change)
                {
                    continue;
                }

                var last = Document;
                try
                {
                    _session.Do(operation.Name, (ProjectContent content) => ModelEdits.Do(content, change));
                }
                catch (EditException refused)
                {
                    _told.Add("       refused in the drag: " + refused.Message);
                    Refused(operation, last, refused);
                    continue;
                }

                Assert.Empty(PmmCompare.Differences(change(before.Document), Document));
            }
        }

        Took(before);
        if (!ReferenceEquals(before.Document, Document))
        {
            _drags[operation.Name] = _drags.GetValueOrDefault(operation.Name) + 1;
        }
    }

    private void Select(Func<PmmDocument, PmmDocument> change)
    {
        var edits = _session.Edits;
        _session.Select(change);
        Assert.Equal(edits, _session.Edits);
        if (!ReferenceEquals(_now.Document, Document))
        {
            Now(_now.Given, _now.Owner);
        }
    }

    /// <summary>To another frame or another model. Only when something is lost on the way it is a step.</summary>
    private void Go(Action<EditSession> goes)
    {
        var (before, edits) = (_now, _session.Edits);
        goes(_session);
        Assert.Equal(edits, _session.Edits);
        if (ReferenceEquals(before.Document, Document))
        {
            return;
        }

        var after = Document;
        Now(before.Given, before.Owner);
        if (!_session.Undo())
        {
            return;
        }

        var back = Document;
        if (_undo.Count == 0 || !ReferenceEquals(back, _undo.Peek().Document))
        {
            // Only the view can have changed before the step.
            Assert.Empty(PmmCompare.Differences(before.Document with { View = back.View, Settings = before.Document.Settings with { TimelineState = back.Settings.TimelineState } }, back));
            _undo.Push(before with { Document = back, Effects = _session.Effects, Print = PrintOf(back) });
        }

        Assert.True(_session.Redo());
        Assert.Same(after, Document);
    }

    private void Undo() => Back(_undo, _redo, _session.Undo);

    private void Redo() => Back(_redo, _undo, _session.Redo);

    private void Back(Stack<State> from, Stack<State> to, Func<bool> goes)
    {
        Assert.Equal(from.Count > 0, goes());
        if (!from.TryPop(out var expected))
        {
            return;
        }

        to.Push(_now);
        _now = expected;
        _undone++;
        Assert.Same(expected.Document, Document);
        Assert.Same(expected.Effects, _session.Effects);
        Assert.Equal(expected.Print, PrintOf(Document));
        CheckEffects(_session.Effects);
        CheckDrafts();
    }

    private void Now(ImmutableDictionary<(bool, int), string> given, (bool, int)? owner)
    {
        // Who has gone takes his with him. A new one has none, also when he has the number of one that went before.
        var there = Document.Models.Select(m => (false, m.Number)).Concat(Document.Accessories.Select(a => (true, a.Number))).ToHashSet();
        _now = new State(Document, _session.Effects, given.RemoveRange(given.Keys.Where(k => !there.Contains(k))), owner is { } its && there.Contains(its) ? owner : null, PrintOf(Document)) { Drafts = _session.Content.Drafts };
    }

    private void SaveAndRead()
    {
        _saves++;
        var print = _now.Print;
        var expected = _save?.Invoke();
        if (expected is null)
        {
            expected = Document;
            var saved = _saver.Save(File, Document, _session.Effects, new FoundFiles(new Dictionary<string, string>()));
            Assert.True(saved is { Done: true, Error: null }, saved.Error);
            Assert.Empty(saved.Notes);
            _session.MarkSaved();
        }

        Assert.False(_session.IsChanged);
        Assert.Equal(print, PrintOf(Document));
        var again = PmmFiles.Read(System.IO.File.ReadAllBytes(File), name => _files.GetValueOrDefault(name));
        Assert.Empty(PmmCompare.Differences(expected, again));
        Assert.Empty(PmmCheck.Added(_first, again));
        var list = Path.ChangeExtension(File, ".emm");
        if (!System.IO.File.Exists(list))
        {
            // One that would say nothing is not made.
            Assert.True(_now is { Given.IsEmpty: true, Owner: null });
            return;
        }

        var effects = EmmReader.Read(new MemoryStream(System.IO.File.ReadAllBytes(list)));
        Assert.Empty(effects.Warnings);
        CheckEffects(effects);
        if (_save is not null || _random.Next(3) != 0)
        {
            return;
        }

        // The program is closed, and the next day the work goes on with what is in the file. What was changed of the models is not in it.
        _told.Add("       opened again");
        (_first, _session, _saver) = (again, new EditSession(again, effects), new ProjectSaver());
        _saver.Opened(File);
        _undo.Clear();
        _redo.Clear();
        Now(_now.Given, _now.Owner);
    }

    /// <summary>Each object under the number that it has now with the effect that it was given, and no other.</summary>
    private void CheckEffects(EmmData? effects)
    {
        Assert.NotNull(effects);
        var expected = EmmOf(Document, _now.Given, _now.Owner);
        Assert.Equal(Lines(expected), Lines(effects));

        static string[] Lines(EmmData list) =>
        [
            .. list.Objects.Select(o => $"{o.Id} {o.IsAccessory} {o.Number} {o.File}"),
            .. list.Tabs.SelectMany(t => t.Entries.Select(e => $"{t.Name} {e.Id} {e.Effect} {e.File}").Order(StringComparer.Ordinal).Prepend($"[{t.Name}] of {t.Owner}")),
        ];
    }

    /// <summary>As MME numbers them: accessories before the models, the models, accessories after them. Said here again, so that the test does not ask the program.</summary>
    private static EmmData EmmOf(PmmDocument document, ImmutableDictionary<(bool, int), string> given, (bool, int)? owner)
    {
        var accessories = document.Accessories.Select((a, i) => (a.DrawOrder, Place: i, Key: (true, a.Number), File: a.File.Text)).OrderBy(a => a.DrawOrder).ThenBy(a => a.Place).ToArray();
        var models = document.Models.Select((m, i) => (m.DrawOrder, Place: i, Key: (false, m.Number), File: m.File.Text)).OrderBy(m => m.DrawOrder).ThenBy(m => m.Place);
        var first = document.Settings.FirstAccessoryAfterModels;
        var all = accessories.Where(a => a.DrawOrder < first).Concat(models).Concat(accessories.Where(a => a.DrawOrder >= first))
            .Select((o, i) => (o.Key, Object: new EmmObject((o.Key.Item1 ? "Acs" : "Pmd") + (i + 1), o.Key.Item1, i + 1, o.File))).ToArray();
        ImmutableArray<EmmEntry> entries = [.. all.Where(o => given.ContainsKey(o.Key)).Select(o => new EmmEntry(o.Object.Id, null, EmmEffect.File, given[o.Key], null))];
        var main = new EmmTab(EmmTab.MainName, "", null, entries);
        return new EmmData
        {
            Version = 3, Warnings = [], Objects = [.. all.Select(o => o.Object)],
            Tabs = owner is { } its ? [main, new EmmTab("Map", all.Single(o => o.Key == its).Object.Id, null, [])] : [main],
        };
    }

    private static string PrintOf(PmmDocument document)
    {
        using var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return Convert.ToHexString(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    private void Tell(int step, string what) => _told.Add($"{step,5}: {what}");

    private static int KeysOf(PmmDocument document) => EditProjects.AllTracks(document).Sum(t => document.Keys(t).Count);
}
