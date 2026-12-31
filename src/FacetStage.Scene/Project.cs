using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>A model that a project plays.</summary>
/// <param name="Index">Position in <see cref="PmmDocument.Models"/>, which <see cref="EmmObjects"/> uses too.</param>
/// <param name="File">Full path of the file that was loaded.</param>
public sealed record PlayedModel(int Index, string File, PmmModel Source, SceneModel Model, ModelMotion Motion)
{
    /// <summary>Where a bone is, as last calculated.</summary>
    /// <param name="bone">Position in <see cref="PmmModel.BoneNames"/>.</param>
    /// <returns>Null when the file of the model has it no more.</returns>
    public Vector3? PlaceOf(int bone) => (uint)bone < (uint)Motion.BonePlaces.Length && Motion.BonePlaces[bone] is >= 0 and var place ? Model.Worlds[place].Translation : null;
}

/// <param name="Place">What the .vac says, if it is one.</param>
public sealed record AccessoryFile(ModelData Data, VacData? Place);

/// <summary>What the files with the name of an object beside it give to it, when nobody chooses anything else.</summary>
/// <param name="Emd">Full path of the .emd, when there is one that can be read. Then <paramref name="Fx"/> does not count.</param>
/// <param name="Lines">What it says, with the files in full, without materials that the object has not.</param>
/// <param name="Fx">Full path of the effect; null when there is none.</param>
public sealed record EffectsBeside(string? Emd, ImmutableArray<EmmEntry> Lines, string? Fx)
{
    /// <summary>When the .emd was written, and its size.</summary>
    internal (DateTime Time, long Size) Stamp { get; init; }

    /// <summary>What was wrong in it.</summary>
    internal ImmutableArray<string> Warnings { get; init; } = [];
}

/// <summary>
/// An MMD project with everything that playing it needs. What is missing is left out and stands in <see cref="Warnings"/>.
/// The values of a time depend on nothing but the time, and on what physics says. Not for use by several threads at once, except for different models.
/// </summary>
public sealed class Project
{
    /// <summary>Full path of the PMM.</summary>
    public required string File { get; init; }

    /// <summary>As read or edited, with all that does not change with time, such as <see cref="PmmDocument.Settings"/>.</summary>
    public required PmmDocument Document { get; init; }

    /// <summary>The camera of now just as it was read, before <see cref="CameraInFile.Read"/>. Null when it is in no file.</summary>
    public PmmCameraNow? CameraAsRead { get; init; }

    /// <summary>Size of the picture.</summary>
    public required int Width { get; init; }

    public required int Height { get; init; }

    /// <summary>The models that are there, in the order of the file.</summary>
    public required ImmutableArray<PlayedModel> Models { get; init; }

    /// <summary>The accessories that are there, in the order of the file.</summary>
    public required ImmutableArray<ProjectAccessory> Accessories { get; init; }

    public required ProjectCamera Camera { get; init; }
    public required ProjectLight Light { get; init; }
    public required ProjectGravity Gravity { get; init; }
    public required ProjectSelfShadow SelfShadow { get; init; }

    /// <summary>Null when the project plays none or it is missing.</summary>
    public WavData? Sound { get; init; }

    /// <summary>Full path of the file of the sound, also when it is switched off or cannot be read; null when there is none.</summary>
    public string? SoundFile { get; init; }

    /// <summary>When that was written that was read: when it is another by now, <see cref="For"/> reads it again.</summary>
    internal DateTime SoundTime { get; init; }

    /// <summary>Full path of the picture behind the scene, also when it is switched off; null when there is none or it is missing.</summary>
    public string? Picture { get; init; }

    /// <summary>The same for the film.</summary>
    public string? Film { get; init; }

    /// <summary>The .emm of the same name beside the project, or null.</summary>
    public EmmData? Effects { get; init; }

    /// <summary>What each object of <see cref="Effects"/> is, by its id.</summary>
    public required IReadOnlyDictionary<string, ProjectObject> EffectObjects { get; init; }

    /// <summary>Full path of each effect file that exists, by its name in <see cref="Effects"/>, and of those in the .emd files.</summary>
    public required IReadOnlyDictionary<string, string> EffectFiles { get; init; }

    /// <summary>For the user, why an effect is not there that <see cref="Effects"/> or an .emd names, by that name.</summary>
    public IReadOnlyDictionary<string, string> MissingEffects { get; init; } = new Dictionary<string, string>();

    /// <summary>What lies beside each object that is there and gives it effects.</summary>
    public IReadOnlyDictionary<ProjectObject, EffectsBeside> EffectsBeside { get; init; } = new Dictionary<ProjectObject, EffectsBeside>();

    /// <summary>For the user: which files are missing, and what else will not be as in MMD.</summary>
    public required ImmutableArray<string> Warnings { get; init; }

    /// <summary>The frame of the last key of all. What is played can end elsewhere, see <see cref="PmmSettings.PlayTo"/>.</summary>
    public required int LastFrame { get; init; }

    /// <summary>Whether a model's IK was given up in the last frame because its file asks for too much.</summary>
    public bool IsCutShort
    {
        get
        {
            foreach (var model in Models)
            {
                if (model.Model.IsCutShort)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Of a picture, in each direction: no graphics card can do more.</summary>
    public const int LargestSize = 16384;

    private PlayedModel[]? _calculationOrder;

    /// <summary>
    /// For each frame back from the asked one, and each model in the order of calculation: how many frames before that one the model still takes something
    /// from; -1 when it need not be solved there.
    /// </summary>
    private int[][]? _needs;

    /// <param name="pmm">Path of the project.</param>
    /// <exception cref="FormatException">It is not a PMM, it is damaged, or it is an old one and a model is missing.</exception>
    /// <exception cref="IOException">The PMM itself cannot be read; all others are only warnings.</exception>
    public static Project Load(string pmm, AssetLocator locator)
    {
        var loader = new ProjectLoader(Path.GetFullPath(pmm), locator);
        return loader.BuildRead(loader.ReadDocument());
    }

    /// <summary>The same for one that does not stand at its own place: a copy of it, whose files are to be looked for as if it did.</summary>
    /// <param name="name">Full path that the project has. It need not be there.</param>
    /// <param name="pmm">What is read instead.</param>
    /// <param name="effects">The list of effects that belongs to it, or null. It need not be there.</param>
    public static Project LoadCopy(string name, string pmm, string? effects, AssetLocator locator)
    {
        var loader = new ProjectLoader(name, effects, locator);
        return loader.BuildRead(loader.ReadDocument(pmm));
    }

    /// <summary>One that is in no file yet.</summary>
    /// <param name="name">A full path for it, at which nothing is read or written.</param>
    public static Project Create(string name, PmmDocument document, AssetLocator locator) => new ProjectLoader(name, null, locator).Build(document);

    /// <summary>
    /// The same project after an edit, for the thread that plays this one. Only what the edit changed is made anew. The models with their poses, the accessories' files, the sound and
    /// the effects are the same objects, and so are the warnings, which are about the files.
    /// </summary>
    /// <exception cref="ArgumentException">Other models or accessories are in it, whose files have to be read first: see <see cref="IsFor"/>.</exception>
    public Project With(PmmDocument document) => ReferenceEquals(document, Document) ? this : With(document, File);

    /// <summary>The same project after it was saved under another name. Nothing is read again.</summary>
    /// <param name="file">Full path.</param>
    public Project At(string file) => file == File ? this : With(Document, file);

    private Project With(PmmDocument document, string file)
    {
        if (!IsFor(document))
        {
            throw new ArgumentException("It is another project, or has other models or accessories.", nameof(document));
        }

        var models = document.Models == Document.Models ? Models : [.. Models.Select(m => document.Models[m.Index] is var source && ReferenceEquals(source, m.Source)
            ? m : m with { Source = source, Motion = m.Motion.With(source) })];
        var accessories = document.Accessories == Document.Accessories ? Accessories : [.. Accessories.Select(a => a.With(document.Accessories[a.Index]))];
        var camera = Camera.With(document.Camera, document.CameraNow, document.View.ViewAngle);
        var light = document.Light == Document.Light ? Light : new ProjectLight(document.Light);
        var gravity = document.Gravity == Document.Gravity ? Gravity : new ProjectGravity(document.Gravity);
        var selfShadow = document.SelfShadow == Document.SelfShadow ? SelfShadow : new ProjectSelfShadow(document.SelfShadow);
        var (width, height) = SizeOf(document.View) ?? (Width, Height);
        return new Project
        {
            File = file,
            Document = document,
            CameraAsRead = CameraAsRead,
            Width = width,
            Height = height,
            Models = models,
            Accessories = accessories,
            Camera = camera,
            Light = light,
            Gravity = gravity,
            SelfShadow = selfShadow,
            LastFrame = LastFrameOf(models, accessories, camera, light, gravity, selfShadow),
            Sound = Sound,
            SoundFile = SoundFile,
            SoundTime = SoundTime,
            Picture = Picture,
            Film = Film,
            Effects = Effects,
            EffectObjects = EffectObjects,
            EffectFiles = EffectFiles,
            MissingEffects = MissingEffects,
            EffectsBeside = EffectsBeside,
            Warnings = Warnings,
            Locator = Locator,
        };
    }

    /// <summary>
    /// The same project with other models, accessories, effects or another sound, which <see cref="With"/> cannot take. What this one has already is used again: the models with their poses, the
    /// files that were read, the sound. The rest is read, but for what the document brings with it (<see cref="PmmModel.Data"/>, <see cref="PmmAccessory.Data"/>): that is there also when its file has
    /// gone. What cannot be found is left out, as when a project is opened.
    /// Meant for a thread of its own: this project can be played meanwhile.
    /// </summary>
    /// <param name="document">Of the same project.</param>
    /// <param name="effects">What its .emm would say now, or null.</param>
    public Project For(PmmDocument document, EmmData? effects) => ReadFor(document, effects, default);

    /// <summary>The same as <see cref="For"/> for a user who may not want to wait.</summary>
    /// <param name="cancel">Before the next file this then throws an <see cref="OperationCanceledException"/>.</param>
    public Project ReadFor(PmmDocument document, EmmData? effects, CancellationToken cancel) => new ProjectLoader(this, cancel).Build(document, effects);

    /// <summary>An accessory that is to come into the project, found and read as those that it names. For a thread of its own.</summary>
    /// <param name="file">The full path of a .x or a .vac.</param>
    /// <exception cref="FormatException">It cannot be read, or the .vac does not lead to a file.</exception>
    /// <exception cref="IOException">The file is not there or cannot be opened.</exception>
    public AccessoryFile ReadAccessory(string file)
    {
        if (!Path.GetExtension(file).Equals(".vac", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(file))
        {
            return new AccessoryFile(ModelLoader.Load(file), null);
        }

        lock (Locator)
        {
            var found = Locator.FindAccessory(file) ?? throw new FormatException($"「{file}」を読めないか、その中に書いてあるアクセサリのファイルが見つかりません。");
            return new AccessoryFile(ModelLoader.Load(found.File), found.Vac);
        }
    }

    /// <summary>The folder of MikuMikuDance.exe, where relative places in <see cref="Effects"/> begin.</summary>
    public string MmdFolder => Locator.MmdFolder;

    /// <summary>Which files its names mean.</summary>
    internal AssetLocator Locator { get; init; } = null!;

    /// <summary>Whether <see cref="With"/> can take it: an edit of this project or of another state of it, in which the models and accessories are the same and at the same places.</summary>
    public bool IsFor(PmmDocument document) => HaveSameFiles(document, Document);

    /// <summary>Whether two states of a project need the same files, for the same models and accessories at the same places, the same sound and the same backgrounds.</summary>
    public static bool HaveSameFiles(PmmDocument a, PmmDocument b)
    {
        var isSame = a.IsOfSameProject(b) && a.Models.Length == b.Models.Length && a.Accessories.Length == b.Accessories.Length && a.Settings.SoundFile == b.Settings.SoundFile
            && a.Settings.PlaysSound == b.Settings.PlaysSound && a.Settings.Picture.File == b.Settings.Picture.File && a.Settings.Film.File == b.Settings.Film.File;
        for (var i = 0; isSame && a.Models != b.Models && i < a.Models.Length; i++)
        {
            isSame = ModelMotion.AreOfOneModel(a.Models[i], b.Models[i]);
        }

        for (var i = 0; isSame && a.Accessories != b.Accessories && i < a.Accessories.Length; i++)
        {
            isSame = a.Accessories[i].File == b.Accessories[i].File && a.Accessories[i].Number == b.Accessories[i].Number;
        }

        return isSame;
    }

    internal static int LastFrameOf(
        ImmutableArray<PlayedModel> models, ImmutableArray<ProjectAccessory> accessories, ProjectCamera camera, ProjectLight light, ProjectGravity gravity, ProjectSelfShadow selfShadow)
    {
        int[] last = [0, .. models.Select(m => m.Motion.LastFrame), .. accessories.Select(a => a.LastFrame), camera.LastFrame, light.LastFrame, gravity.LastFrame, selfShadow.LastFrame];
        return last.Max();
    }

    /// <summary>The size of the picture that a project asks for; null when it cannot be used.</summary>
    public static (int Width, int Height)? SizeOf(PmmView view) =>
        view is { Width: > 0 and <= LargestSize, Height: > 0 and <= LargestSize } ? (view.Width, view.Height) : null;

    /// <summary>
    /// Gives all models the values of a time, without calculating the bones. <see cref="Solve"/> and <see cref="SolveBeforePhysics"/> contain it.
    /// </summary>
    public void Apply(float frame, PoseSource source = PoseSource.Motion)
    {
        foreach (var model in Models)
        {
            Apply(model, frame, source);
        }
    }

    /// <param name="frame">Means nothing for <see cref="PoseSource.Now"/>. So the frames before the shown one, which bones and models that hang on later ones ask for, are the shown one
    /// itself: ASSUMED, as MMD standing still has drawn the same before.</param>
    private static void Apply(PlayedModel model, float frame, PoseSource source)
    {
        if (source == PoseSource.Now)
        {
            model.Motion.ApplyNow(model.Model);
        }
        else
        {
            model.Motion.Apply(frame, model.Model);
        }
    }

    /// <summary>
    /// Calculates all bones of a time, without physics (FacetStage.Physics.ProjectPhysics plays with it): just both halves, one after the other.
    /// Afterwards the models have their matrices, and camera and accessories can be asked with <see cref="BoneWorlds.Solved"/>.
    /// </summary>
    public void Solve(float frame, PoseSource source = PoseSource.Motion)
    {
        SolveBeforePhysics(frame, source);
        SolveAfterPhysics();
    }

    /// <summary>
    /// The first half of a frame: all that MMD calculates before physics. The models are taken in the project's order of calculation. Where one hangs on
    /// another that comes later, or a bone takes something from a later bone of its model, <see cref="MmdAssumptions.FrameOfLaterParent"/> says from
    /// when, and that time is calculated too, for the models that matter; so the result does not depend on what was calculated before.
    /// <para>
    /// These earlier frames are solved in both halves without physics, and must not reach it: physics has only the frame that is asked for, after
    /// this returns. See also <see cref="SceneModel.SolveAfterPhysics"/>.
    /// </para>
    /// </summary>
    public void SolveBeforePhysics(float frame, PoseSource source = PoseSource.Motion) => SolveUnlessGivenUp(frame, source, default);

    /// <summary>The same as <see cref="SolveBeforePhysics"/> for a user who may not want to wait.</summary>
    /// <param name="cancel">Between two models this then throws an <see cref="OperationCanceledException"/>. The models are to be solved again before anybody uses them.</param>
    public void SolveUnlessGivenUp(float frame, PoseSource source, CancellationToken cancel)
    {
        var order = _calculationOrder ??= [.. Models.OrderBy(m => m.Source.CalculationOrder)];
        Apply(frame, source);
        var earliest = FindEarlierFrames(order, frame, source, out var hasLaterParent);
        for (var back = earliest; back > 0; back--)
        {
            SolveEarlier(order, FrameBefore(frame, back), source, back, isApplied: back == earliest, cancel);
        }

        if (earliest > 0)
        {
            Apply(frame, source);
        }
        else if (hasLaterParent)
        {
            // There is no frame before, so all stand as they are now.
            Array.ForEach(order, m => m.Model.Matrices = MatrixState.Unknown);
            foreach (var model in order)
            {
                cancel.ThrowIfCancellationRequested();
                SolveAfterItsParents(model.Model, true);
            }

            return;
        }

        foreach (var model in order)
        {
            cancel.ThrowIfCancellationRequested();
            model.Model.SolveBeforePhysics();
        }
    }

    private static float FrameBefore(float frame, int back)
    {
        for (; back > 0; back--)
        {
            frame = MmdAssumptions.FrameOfLaterParent(frame);
        }

        return frame;
    }

    /// <summary>
    /// Fills <see cref="_needs"/>. A model that hangs on another needs that one at the same frame, or when that is calculated later, for the asked
    /// frame, at the one before; each with as many frames before as its own bones ask for.
    /// </summary>
    /// <returns>How many frames before the asked one have to be solved; then the models of the earliest have its values.</returns>
    private int FindEarlierFrames(PlayedModel[] order, float frame, PoseSource source, out bool hasLaterParent)
    {
        const int most = MmdAssumptions.MostEarlierFrames;
        hasLaterParent = HasLaterParent(order);
        if (!hasLaterParent && !HasLaterBones(order))
        {
            return 0;
        }

        var needs = _needs ??= NoNeeds(order.Length);
        for (var i = 0; i < order.Length; i++)
        {
            needs[0][i] = order[i].Model.EarlierFrames;
        }

        for (var back = 0; back < most; back++)
        {
            var (now, before) = (needs[back], needs[back + 1]);
            var earlier = MmdAssumptions.FrameOfLaterParent(frame);
            var isNeeded = back == 0 && hasLaterParent;
            for (var i = 0; i < order.Length; i++)
            {
                before[i] = Math.Max(now[i] - 1, -1);
                isNeeded |= before[i] >= 0;
            }

            if (!isNeeded || !(earlier < frame))
            {
                return back;
            }

            frame = earlier;
            if (back == 0)
            {
                for (var i = 0; i < order.Length; i++)
                {
                    NeedParents(order, i, before, source, onlyLater: true);
                }
            }

            for (var i = 0; i < order.Length; i++)
            {
                if (before[i] >= 0)
                {
                    Apply(order[i], frame, source);
                }
            }

            // Whoever is new here brings those that it hangs on, until there are no more.
            for (var isNew = true; isNew;)
            {
                isNew = false;
                for (var i = 0; i < order.Length; i++)
                {
                    isNew |= before[i] >= 0 && NeedParents(order, i, before, source, onlyLater: false, frame);
                }
            }

            if (back == 0 && hasLaterParent)
            {
                // Models that hang on each other in a ring are begun at the first of all, so all have to be there.
                for (var i = 0; i < order.Length; i++)
                {
                    if (before[i] < 0)
                    {
                        before[i] = 0;
                        Apply(order[i], frame, source);
                    }
                }
            }
        }

        return most;
    }

    /// <summary>Apart, as what a lambda captures is allocated whenever its method is called.</summary>
    private static int[][] NoNeeds(int models) => [.. Enumerable.Range(0, MmdAssumptions.MostEarlierFrames + 1).Select(_ => new int[models])];

    private static bool HasLaterBones(PlayedModel[] order)
    {
        foreach (var model in order)
        {
            if (model.Model.EarlierFrames > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Notes that the models are needed on which one hangs, with all that they need themselves.</summary>
    /// <param name="onlyLater">Those that are calculated after it.</param>
    /// <param name="frame">When given, new ones get its values.</param>
    /// <returns>Whether that is anything new.</returns>
    private static bool NeedParents(PlayedModel[] order, int child, int[] needs, PoseSource source, bool onlyLater, float? frame = null)
    {
        var model = order[child].Model;
        var isNew = Need(model.RootParent.Model);
        foreach (ref readonly var parent in model.OutsideParents)
        {
            isNew |= Need(parent.Model);
        }

        return isNew;

        bool Need(SceneModel? parent)
        {
            if (parent is null || PlaceOf(order, parent) is not (>= 0 and var place) || place == child || (onlyLater && place < child) || needs[place] >= parent.EarlierFrames)
            {
                return false;
            }

            if (needs[place] < 0 && frame is { } time)
            {
                Apply(order[place], time, source);
            }

            needs[place] = parent.EarlierFrames;
            return true;
        }
    }

    /// <summary>Both halves of a frame before the asked one, without physics, of the models that are needed there.</summary>
    private void SolveEarlier(PlayedModel[] order, float frame, PoseSource source, int back, bool isApplied, CancellationToken cancel)
    {
        var (needs, next) = (_needs![back], _needs[back - 1]);
        for (var i = 0; i < order.Length; i++)
        {
            if (needs[i] < 0)
            {
                continue;
            }

            if (!isApplied)
            {
                Apply(order[i], frame, source);
            }

            order[i].Model.Matrices = MatrixState.Unknown;
        }

        for (var i = 0; i < order.Length; i++)
        {
            if (needs[i] >= 0)
            {
                cancel.ThrowIfCancellationRequested();
                SolveAfterItsParents(order[i].Model, false);
            }
        }

        for (var i = 0; i < order.Length; i++)
        {
            if (needs[i] >= 0)
            {
                order[i].Model.SolveAfterPhysics();
                if (next[i] >= 0)
                {
                    order[i].Model.KeepForNextFrame();
                }
            }
        }
    }

    /// <summary>
    /// The second half; between the two, physics may move bones with <see cref="SceneModel.SetPhysicsWorld"/>.
    /// <para>
    /// A model that hangs on a bone of another keeps the place that this bone had in the first half: it does not see what physics did to it, nor what is
    /// calculated after physics. That is ASSUMED, as MMD places the models before it starts physics, and no project decides it.
    /// </para>
    /// </summary>
    public void SolveAfterPhysics()
    {
        foreach (var model in Models)
        {
            model.Model.SolveAfterPhysics();
        }
    }

    private static bool HasLaterParent(PlayedModel[] order)
    {
        for (var i = 0; i < order.Length; i++)
        {
            if (IsLater(order[i].Model.RootParent.Model, i))
            {
                return true;
            }

            foreach (ref readonly var parent in order[i].Model.OutsideParents)
            {
                if (IsLater(parent.Model, i))
                {
                    return true;
                }
            }
        }

        return false;

        bool IsLater(SceneModel? parent, int place) => parent is not null && PlaceOf(order, parent) > place;
    }

    private static int PlaceOf(PlayedModel[] order, SceneModel model)
    {
        for (var i = 0; i < order.Length; i++)
        {
            if (order[i].Model == model)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Models that hang on each other in a ring: the one that is reached again counts as none for the one that asked.</summary>
    private static void SolveAfterItsParents(SceneModel model, bool swings)
    {
        if (model.Matrices != MatrixState.Unknown)
        {
            return;
        }

        model.Matrices = MatrixState.Waiting;
        if (model.RootParent.Model is { } root)
        {
            SolveAfterItsParents(root, swings);
        }

        foreach (ref readonly var parent in model.OutsideParents)
        {
            if (parent.Model is { } other)
            {
                SolveAfterItsParents(other, swings);
            }
        }

        model.SolveBeforePhysics(swings);
    }
}
