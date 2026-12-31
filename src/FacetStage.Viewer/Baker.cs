using System.Collections.Immutable;
using System.Security.Cryptography;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// ベイク: writes a project whose swing is in its keys, and such motions, into files. It has a project of its own to play, so the one that is open and the files of it stay as they are. It knows no window:
/// a command or another program can use it as well.
/// </summary>
internal sealed class Baker
{
    /// <summary>For each bone and frame: the pose and the place where it was (<see cref="BakedTrack"/>), and while they are copied both are there twice.</summary>
    private const long BytesOfPose = 2 * 40;

    /// <summary>For the swing alone. A longer project is refused, as the program would end in the middle without memory.</summary>
    private const long MostMemory = 2L * 1024 * 1024 * 1024;

    /// <summary>Of a key of a bone in a project.</summary>
    private const int BytesOfKey = 58;

    private const int LongestName = 255;

    /// <summary>Keeps the PC from sleeping until it is disposed, on the thread of <see cref="Run"/>. Tests have another one.</summary>
    internal Func<IDisposable> KeepsAwake { get; init; } = static () => new KeepAwake();

    /// <summary>With the folder of MMD. Tests have another one.</summary>
    internal Func<string, ProjectSaver> Saver { get; init; } = static mmdFolder => new ProjectSaver(mmdFolder);

    /// <summary>Gets a fault of the program that comes when the first files have their names already, as only the result tells of it then. Null for the console alone.</summary>
    internal ErrorLog? Log { get; init; }

    /// <summary>For tests: called with each place just before a file gets it.</summary>
    internal Action<string> BeforeName { get; init; } = static _ => { };

    /// <summary>For tests: called with the place of each motion when it is written, but does not stand there yet.</summary>
    internal Action<string> MotionWritten { get; init; } = static _ => { };

    /// <summary>All models of the project, and whether they can be baked.</summary>
    public static ImmutableArray<BakeChoice> ChoicesOf(PmmDocument document) =>
    [
        .. document.Models.Select((model, i) =>
        {
            var bones = PhysicsKeys.BonesOf(model).Length;
            return new BakeChoice(i, SpokenNames.Of(model), bones, model.Data is null ? Texts.BakeWithoutFile
                : bones > 0 ? null : ProjectBones.SwingNotInProject(model).IsEmpty ? Texts.BakeWithoutSwing : Texts.BakeWithoutPlace);
        }),
    ];

    /// <summary>Quick: nothing is calculated or written.</summary>
    public BakeCheck Check(Project project, BakePlan plan, PlayOptions options)
    {
        var models = ModelsOf(plan);
        if (Refuse(project, plan, models, options) is { } refusal)
        {
            return new BakeCheck(refusal, [], []);
        }

        return new BakeCheck(null, [.. PlacesOf(project, plan, models).All.Where(File.Exists)], [.. NotesOf(project, plan, models)]);
    }

    /// <summary>The same as far as it can be said before anybody knows where the files go. Nothing is <see cref="BakeCheck.Replaced"/>. On any thread; <paramref name="project"/> is only read.</summary>
    /// <param name="plan">Its places only say which files are wanted.</param>
    public static BakeCheck CheckWithoutPlaces(Project project, BakePlan plan, PlayOptions options)
    {
        var models = ModelsOf(plan);
        return RefuseWork(project, plan, models, options) is { } refusal ? new BakeCheck(refusal, [], []) : new BakeCheck(null, [], [.. NotesOf(project, plan, models)]);
    }

    /// <summary>
    /// Bakes. On any thread; <paramref name="project"/> is only read, and nobody's pose changes. Errors that a user can do something about are in the result; others are thrown while nothing is written yet.
    /// Until the first file has its name all is as before, whatever happens, and it can be cancelled; from then on it only takes a moment, and what is in its place stays there.
    /// </summary>
    /// <param name="options">With which it is played; a film has the same.</param>
    /// <param name="progress">Called on this thread, often: counts the frames that are calculated, and then again those of the baked project that are compared with them.</param>
    /// <param name="replaced">
    /// The files that may go, as <see cref="Check"/> has named them and the user has agreed; null for all that are there. With another one there nothing begins. What comes or changes only after the
    /// beginning is somebody else's work, and stays in any case.
    /// </param>
    public BakeResult Run(Project project, BakePlan plan, PlayOptions options, Action<FilmProgress> progress, CancellationToken cancel, IReadOnlyCollection<string>? replaced)
    {
        var models = ModelsOf(plan);
        if (Refuse(project, plan, models, options) is { } refusal)
        {
            return new BakeResult(BakeEnd.Failed, [], refusal, []);
        }

        var places = PlacesOf(project, plan, models);
        var agreed = replaced?.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (agreed is not null && places.All.Where(place => File.Exists(place) && !agreed.Contains(place)).ToArray() is { Length: > 0 } others)
        {
            return new BakeResult(BakeEnd.Failed, [], Texts.BakeIsThere(others), []);
        }

        using var awake = KeepsAwake();
        var (warnings, notes, stages) = (new List<string>(), new List<(string Place, string Text)>(), new List<Stage>());
        BakeResult result;
        try
        {
            result = Run(project, plan, models, places, agreed, options, progress, warnings, notes, stages, cancel);
        }
        finally
        {
            stages.ForEach(stage => stage.Discard());
        }

        // Of files that nobody got there is nothing to say. The project gets its name before the motions, so when any file is there, what was said while it was saved counts.
        return result with { Warnings = [.. result.Files.IsEmpty ? [] : warnings, .. notes.Where(note => result.Files.Contains(note.Place)).Select(note => note.Text), .. stages.Where(stage => stage.IsThere).Select(stage => Texts.BakeFolderStays(stage.Folder))] };
    }

    /// <param name="agreed">Full paths; null for all.</param>
    /// <param name="warnings">Gets those that count as soon as any file is written.</param>
    /// <param name="notes">Gets those that count only when the motion with this place is written.</param>
    /// <param name="stages">Gets the folders that have to go afterwards.</param>
    private BakeResult Run(Project project, BakePlan plan, ImmutableArray<int> models, Places places, HashSet<string>? agreed, PlayOptions options, Action<FilmProgress> progress,
        List<string> warnings, List<(string Place, string Text)> notes, List<Stage> stages, CancellationToken cancel)
    {
        var written = ImmutableArray.CreateBuilder<string>();
        try
        {
            // As they are now they may go.
            var stamps = new Dictionary<string, string>();
            foreach (var place in places.All)
            {
                if (StampOf(place) is { } stamp)
                {
                    if (agreed?.Contains(place) == false)
                    {
                        return Failed(Texts.BakeIsThere([place]));
                    }

                    stamps[place] = stamp;
                }
            }

            // Where nothing can be written, nobody should wait for it.
            foreach (var home in places.All.Select(place => Path.GetDirectoryName(place)!).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Stage.At(home, stages).Discard();
            }

            var (after, baked) = Calculate(project, plan.Last, models, options, progress, warnings, cancel);
            Write(project, plan, places, after, baked, stages, stamps.Keys, warnings, notes, cancel);
            cancel.ThrowIfCancellationRequested();
            var files = stages.SelectMany(stage => stage.Files).ToArray();

            // One that has come meanwhile would be taken for the list of the baked project, which has none.
            if (places.List is { } list && files.All(file => file.Place != list) && File.Exists(list))
            {
                return Failed(Texts.BakeNameIsTaken(list));
            }

            // All of them before the first gets its name: else some would be new, and the others as before.
            if (files.Select(file => ProblemAt(file.Place, stamps.GetValueOrDefault(file.Place))).OfType<string>().FirstOrDefault() is { } taken)
            {
                return Failed(taken);
            }

            foreach (var (beside, place) in files)
            {
                BeforeName(place);
                if (Put(beside, place, stamps.GetValueOrDefault(place)) is { } problem)
                {
                    return Failed(problem);
                }

                written.Add(place);
            }

            return new BakeResult(BakeEnd.Done, written.ToImmutable(), null, []);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return new BakeResult(BakeEnd.Cancelled, [], null, []);
        }
        catch (Exception error) when (error is OutOfMemoryException or EditException or WriteException || Program.IsExpected(error))
        {
            // It can have the name of a file that was to get another one.
            var text = error is OutOfMemoryException ? Texts.BakeWithoutMemory : stages.Aggregate(Speech.Details(ErrorText.Of(error)), (said, stage) => stage.WithPlaces(said));
            return Failed(text);
        }
        catch (Exception error) when (written.Count > 0)
        {
            // A fault of the program. But the user must hear which files are there.
            return Failed(ErrorText.InWindow(error, Log));
        }

        BakeResult Failed(string error) => new(BakeEnd.Failed, written.ToImmutable(), error, []);
    }

    /// <summary>How the motions are called, without their folder; none of them as another one, also for Windows.</summary>
    /// <param name="project">Its file, with or without a folder.</param>
    /// <param name="models">Positions in <see cref="PmmDocument.Models"/>.</param>
    public static ImmutableArray<string> MotionNamesOf(string project, PmmDocument document, IEnumerable<int> models)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. models.Select(model => Enumerable.Range(1, int.MaxValue - 1)
            .Select(number => Named($"{NameOf(project)}_{document.Models[model].ShownName}", $"{(number > 1 ? $"({number})" : "")}_{Texts.Baked}.vmd")).First(known.Add))];
    }

    /// <summary>The name of a project without its folder and ending. A point can also stand within it.</summary>
    internal static string NameOf(string project) => ProjectFile.Is(project) ? Path.GetFileNameWithoutExtension(project) : Path.GetFileName(project);

    /// <summary>A name for a file, without the letters that Windows does not take, and cut in front of the ending where it is too long.</summary>
    internal static string Named(string start, string ending)
    {
        var name = string.Join('_', start.Split(Path.GetInvalidFileNameChars()));
        var length = Math.Min(name.Length, LongestName - ending.Length);

        // Not through a letter that has two places.
        return name[..(length < name.Length && length > 0 && char.IsHighSurrogate(name[length - 1]) ? length - 1 : length)] + ending;
    }

    private static ImmutableArray<int> ModelsOf(BakePlan plan) => [.. plan.Models.Distinct().Order()];

    /// <summary>Full paths. The list of effects of the baked project is there also when it does not need one: then a list that is there would be taken for its own.</summary>
    /// <param name="Motions">In the order of the models.</param>
    private sealed record Places(string? Pmm, string? List, ImmutableArray<string> Motions)
    {
        public IEnumerable<string> All => new[] { Pmm, List }.OfType<string>().Concat(Motions);
    }

    private static Places PlacesOf(Project project, BakePlan plan, ImmutableArray<int> models)
    {
        var pmm = plan.Pmm is null ? null : Path.GetFullPath(plan.Pmm);
        return new Places(pmm, pmm is null ? null : ProjectSaver.ListOf(pmm),
            plan.MotionFolder is { } folder ? [.. MotionNamesOf(project.File, project.Document, models).Select(name => Path.Combine(Path.GetFullPath(folder), name))] : []);
    }

    // ---- What is looked at before ----

    private static string? Refuse(Project project, BakePlan plan, ImmutableArray<int> models, PlayOptions options)
    {
        if (RefuseWork(project, plan, models, options) is { } refusal)
        {
            return refusal;
        }

        // With another ending it could also be one of the motions, or its own list of effects.
        if (plan.Pmm is { } pmm && !ProjectFile.Is(pmm))
        {
            return Texts.BakeNeedsPmm;
        }

        if (plan.MotionFolder is { } folder && !Directory.Exists(folder))
        {
            return Texts.BakeNoFolder(folder);
        }

        return RefusePlaces(project, PlacesOf(project, plan, models).All);
    }

    /// <summary>What there is against it wherever the files go.</summary>
    private static string? RefuseWork(Project project, BakePlan plan, ImmutableArray<int> models, PlayOptions options)
    {
        var (document, choices) = (project.Document, ChoicesOf(project.Document));
        if (SwingBake.ModeOf(project, options) == PhysicsMode.Off)
        {
            return document.Models.Any(BakeEdits.IsBaked) ? Texts.BakeAgain : Texts.BakeWithoutPhysics;
        }

        if (choices.All(choice => choice.WhyNot is not null))
        {
            return Texts.BakeWithoutModels;
        }

        if (models.IsEmpty)
        {
            return Texts.BakeChoosesNoModel;
        }

        if (models.Select(model => choices[model]).FirstOrDefault(choice => choice.WhyNot is not null) is { WhyNot: { } why } wrong)
        {
            return Texts.BakeNotThis(wrong.Name, why);
        }

        if (plan.Last is < 0 or > KeyEdits.LastFrame)
        {
            return Texts.BakeFramesOutside(KeyEdits.LastFrame);
        }

        if (plan.Pmm is null && plan.MotionFolder is null)
        {
            return Texts.BakeWritesNothing;
        }

        return RefuseSize(project, plan, models);
    }

    private static string? RefuseSize(Project project, BakePlan plan, ImmutableArray<int> models)
    {
        var document = project.Document;
        if (plan.MotionFolder is not null && models.Select(model => (Model: model, Size: BakedMotions.SizeOf(document, model, plan.Last, plan.Part))).Where(m => m.Size > VmdReader.MaxSize).ToArray() is { Length: > 0 } large)
        {
            return Texts.BakeMotionTooLarge(NamesOf(document, large.Select(m => m.Model)), large.Max(m => m.Size), VmdReader.MaxSize);
        }

        if (plan.Pmm is not null && AddedTo(document, plan.Last, models) + (File.Exists(project.File) ? new FileInfo(project.File).Length : 0) is > PmmReader.MaxSize and var size)
        {
            return Texts.BakeProjectTooLarge(size, PmmReader.MaxSize);
        }

        var poses = models.Sum(model => ProjectBones.InSwing(document.Models[model]).Length * (plan.Last + 1L));
        return poses * BytesOfPose > MostMemory ? Texts.BakeNeedsMemory(poses * BytesOfPose, MostMemory) : null;
    }

    private static string? RefusePlaces(Project project, IEnumerable<string> places)
    {
        string[] used = [.. ProjectFile.FilesOf(project)];
        foreach (var place in places)
        {
            if (OutputFiles.FindSame(place, used) is not null)
            {
                return Texts.BakeOverProject(place);
            }

            try
            {
                OutputFiles.CheckPlace(place);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return Speech.Details(ErrorText.Of(error));
            }
        }

        return null;
    }

    /// <summary>By about so many bytes a baked project is larger.</summary>
    private static long AddedTo(PmmDocument document, int last, ImmutableArray<int> models) =>
        models.Sum(model => ProjectBones.InSwing(document.Models[model]).Sum(bone => last + 1L - document.Models[model].Bones[bone.Bone].Count(key => key.Frame <= last))) * BytesOfKey;

    private static string[] NamesOf(PmmDocument document, IEnumerable<int> models) => [.. models.Select(model => SpokenNames.Of(document.Models[model]))];

    private static IEnumerable<string> NotesOf(Project project, BakePlan plan, ImmutableArray<int> models)
    {
        var document = project.Document;
        yield return Texts.BakeSize(plan.Pmm is null ? null : AddedTo(document, plan.Last, models), plan.MotionFolder is null ? null : models.Sum(model => BakedMotions.SizeOf(document, model, plan.Last, plan.Part)));

        // Where it is played on behind the last key the swing goes on, too. But a range that ends one frame behind the last key is usual, and no news.
        var played = (int)Math.Min(PlayRange.Of(project).Last, KeyEdits.LastFrame);
        if (project.LastFrame > plan.Last || played > plan.Last + 1)
        {
            yield return Texts.BakeGoesOn(plan.Last, played > project.LastFrame + 1 ? played : project.LastFrame);
        }

        if (ChoicesOf(document).Any(choice => choice.WhyNot is null && !models.Contains(choice.Model)))
        {
            yield return Texts.BakeOthersChange;
        }

        foreach (var model in models.Select(model => document.Models[model]))
        {
            if (ProjectBones.SwingNotInProject(model) is { IsEmpty: false } bones)
            {
                yield return Texts.BakeBonesNotInProject(SpokenNames.Of(model), [.. bones.Select(bone => model.Data!.Bones[bone].Name)]);
            }
        }

        if (plan.MotionFolder is null)
        {
            yield break;
        }

        foreach (var model in models)
        {
            if (BakedMotions.Lost(document, model, plan.Part) is { IsEmpty: false } lost)
            {
                yield return Texts.BakeMotionNotes(SpokenNames.Of(document.Models[model]), lost);
            }
        }

        if (models.Where(model => document.Models[model].Display.Any(key => key.Parents.Any(parent => !parent.IsNone))).ToArray() is { Length: > 0 } hanging)
        {
            yield return Texts.BakeParentsStay(NamesOf(document, hanging));
        }
    }

    // ---- The work ----

    /// <returns>The baked project, and what its keys are made of.</returns>
    private static (PmmDocument After, ImmutableArray<BakedModel> Baked) Calculate(
        Project project, int last, ImmutableArray<int> models, PlayOptions options, Action<FilmProgress> progress, List<string> warnings, CancellationToken cancel)
    {
        var frames = last + 1;
        var baked = SwingBake.Run(Own(project.Document), models, last, options, done => progress(new FilmProgress(done, 2 * frames)), warnings, cancel);
        var after = BakeEdits.Apply(project.Document, baked, last, (int)SwingBake.ModeOf(project, options));
        SwingBake.Check(Own(after), baked, options, done => progress(new FilmProgress(frames + done, 2 * frames)), warnings, cancel);
        return (after, baked);

        // One with models of its own, that stand as nobody else sees. What it would sound like nobody hears.
        Project Own(PmmDocument document) =>
            Project.Create(project.File, document with { Settings = document.Settings with { PlaysSound = false } }, new AssetLocator(project.MmdFolder, project.File));
    }

    /// <summary>Writes all files beside their places, and reads each again.</summary>
    /// <param name="stages">Gets the folders that they are in, also when it does not come to its end.</param>
    /// <param name="notes">Gets what is to be said of a motion, with its place.</param>
    private void Write(Project project, BakePlan plan, Places places, PmmDocument after, ImmutableArray<BakedModel> baked, List<Stage> stages, ICollection<string> there,
        List<string> warnings, List<(string Place, string Text)> notes, CancellationToken cancel)
    {
        if (places is { Pmm: { } pmm, List: { } list })
        {
            var stage = Stage.At(Path.GetDirectoryName(pmm)!, stages);
            var file = stage.Place(pmm, "a.pmm");

            // A new one: it does not know the open project, which is no less unsaved after this.
            var saver = Saver(project.MmdFolder);
            var result = saver.Save(file, after, project.Effects, FoundFiles.Of(project));
            if (result.ListReason is { } reason)
            {
                throw new EditException(Texts.BakeListNotWritten(list, reason));
            }

            if (result.Error is { } error)
            {
                throw new EditException(error);
            }

            warnings.AddRange(result.Notes);
            var ofEffects = ProjectSaver.ListOf(file);
            if (!File.Exists(ofEffects) && there.Contains(list))
            {
                // It says something about the project that is replaced.
                saver.SaveList(file, ofEffects, new EmmData { Version = 3, Objects = [], Tabs = [new EmmTab(EmmTab.MainName, "", null, [])], Warnings = [] });
            }

            if (File.Exists(ofEffects))
            {
                stage.Place(list, Path.GetFileName(ofEffects));
            }
        }

        foreach (var (i, (place, model)) in places.Motions.Zip(baked).Index())
        {
            cancel.ThrowIfCancellationRequested();
            var stage = i == 0 ? Stage.At(Path.GetDirectoryName(place)!, stages) : stages[^1];
            var motion = BakedMotions.Of(after, model, plan.Part);
            MotionFiles.Save(stage.Place(place, $"{i}.vmd"), motion);

            // How far the swing moves a bone is known only now.
            var source = after.Models[model.Model];
            if (BakedMotions.LostInMmd(source, motion) is { } lost)
            {
                notes.Add((place, Texts.BakeMotionNotes(SpokenNames.Of(source), [lost])));
            }

            MotionWritten(place);
        }
    }

    /// <param name="stamp">As for <see cref="Put"/>.</param>
    /// <returns>For the user, why no file of ours may come to this place; null when it may.</returns>
    private static string? ProblemAt(string place, string? stamp)
    {
        if (stamp is null)
        {
            return Path.Exists(place) ? Texts.BakeNameIsTaken(place) : null;
        }

        return StampOf(place) is { } now && now != stamp ? Texts.BakeChangedMeanwhile(place) : null;
    }

    /// <summary>Gives a file its name.</summary>
    /// <param name="stamp">Of the one that was there in the beginning, which may go as it was; null when there was none.</param>
    /// <returns>For the user, why that could not be; null when it has it.</returns>
    private static string? Put(string beside, string place, string? stamp)
    {
        try
        {
            // As late as possible. What is gone cannot be lost.
            if (stamp is not null && StampOf(place) is { } now)
            {
                if (now != stamp)
                {
                    return Texts.BakeChangedMeanwhile(place);
                }

                OutputFiles.Exchange(beside, place);
                return null;
            }

            return OutputFiles.PutNew(beside, place) ? null : Texts.BakeNameIsTaken(place);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Most reasons name the file already.
            var reason = ErrorText.Of(error).Replace(beside, place);
            return reason.Contains(place, StringComparison.OrdinalIgnoreCase) ? Speech.Details(reason) : Texts.BakeNotWritten(place, reason);
        }
    }

    /// <summary>Of all bytes, as the time and the length can stay the same. Null when there is no file.</summary>
    private static string? StampOf(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>A folder beside the places of files, on the same disk, so that a file gets there in one step. It is there only while they are written.</summary>
    private sealed class Stage
    {
        private readonly string _folder, _home;
        private readonly List<(string Beside, string Place)> _files = [];

        private Stage(string home) => (_home, _folder) = (home, Path.Combine(home, $"facetstage-{Path.GetRandomFileName()}"));

        public string Folder => _folder;

        /// <summary>Also after <see cref="Discard"/>, when somebody holds it.</summary>
        public bool IsThere => Directory.Exists(_folder);

        /// <summary>In the order in which they were asked for.</summary>
        public IEnumerable<(string Beside, string Place)> Files => _files;

        /// <param name="stages">Gets it before anything is on the disk.</param>
        public static Stage At(string home, List<Stage> stages)
        {
            var stage = new Stage(home);
            stages.Add(stage);

            // Not the way to it, when that has gone.
            if (!Directory.Exists(home))
            {
                throw Speech.Ours(new DirectoryNotFoundException(Texts.BakeNoFolder(home)));
            }

            Directory.CreateDirectory(stage._folder);
            return stage;
        }

        /// <param name="place">Where it belongs.</param>
        /// <param name="name">Short, as that of the place with the folder in front can be too long.</param>
        /// <returns>Where to write it.</returns>
        public string Place(string place, string name)
        {
            var beside = Path.Combine(_folder, name);
            _files.Add((beside, place));
            return beside;
        }

        /// <summary>What is said about its files, said about their places.</summary>
        public string WithPlaces(string text) => _files.Aggregate(text, (said, file) => said.Replace(file.Beside, file.Place)).Replace(_folder, _home);

        public void Discard()
        {
            // A virus scanner can hold one of them for a moment.
            const int tries = 5, pause = 100;
            for (var left = tries - 1; Directory.Exists(_folder); left--)
            {
                try
                {
                    Directory.Delete(_folder, recursive: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    if (left == 0)
                    {
                        return;
                    }

                    Thread.Sleep(pause);
                }
            }
        }
    }
}
