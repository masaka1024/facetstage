using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Exchange;

/// <summary>A project that is worked on as in the window of FacetStage, but by calls: the same edits, the same session, the same saving.</summary>
/// <param name="mmd">The folder of the MMD that has the files.</param>
internal sealed class Studio(string mmd, EditSession session, FoundFiles found, ProjectSaver saver)
{
    /// <summary>What the panel chooses when it is new: a key gets the smooth curves, and physics goes on.</summary>
    private static readonly RegisterOptions Usual = new(SetsCurves: true, WithPhysics: true);

    private readonly List<string> _notes = [];

    public PmmDocument Document => session.Document;

    public EmmData? Effects => session.Effects;

    /// <summary>What the user is told on the way.</summary>
    public IReadOnlyList<string> Notes => _notes;

    public static Studio New(string mmd) => new(mmd, new EditSession(ModelEdits.NewProject()), new FoundFiles(new Dictionary<string, string>()), new ProjectSaver(mmd));

    public static Studio Open(string mmd, string file)
    {
        var saver = new ProjectSaver(mmd);
        saver.Opened(file);
        var project = Project.Load(file, new AssetLocator(mmd, file));

        // While a model is edited MMD has its own view in the place of the camera. The window writes back what it read when nobody has touched the view, and here nobody can.
        var document = new NowValues(project.Document).WhenOpened();
        return new Studio(mmd, new EditSession(document, project.Effects), FoundFiles.Of(project), saver) { _asRead = project.CameraAsRead is { } read && !document.View.IsEditingCamera ? read : null };
    }

    private PmmCameraNow? _asRead;

    public void Save(string file)
    {
        var result = saver.Save(file, WithView(), Effects, found);
        if (!result.Done || result.Error is not null)
        {
            throw new IOException(result.Error);
        }

        _notes.AddRange(result.Notes);
        session.MarkSaved();
    }

    /// <summary>What the file has to say: the files where they were found.</summary>
    public PmmDocument Written() => found.In(WithView());

    private PmmDocument WithView()
    {
        var now = Document.CameraNow;
        return Document.View.IsEditingCamera ? Document
            : Document with { CameraNow = _asRead ?? now with { Eye = CameraInFile.EyeOf(CameraInFile.ViewOf(now, Document.View.ViewAngle)) } };
    }

    public void Do(string name, Func<PmmDocument, PmmDocument> edit)
    {
        var before = Document;
        session.Do(Wording.Same(name), content => ModelEdits.Do(content, edit, mmd, _notes));
        if (ReferenceEquals(before, Document))
        {
            throw new InvalidOperationException($"「{name}」は何も変えませんでした。");
        }
    }

    /// <summary>An edit of the assignment of effects. They must be complete already, as in a project that MME has saved: there is no renderer here that knows what each object gets by itself.</summary>
    public void DoEffects(string name, Func<ProjectContent, ProjectContent> edit)
    {
        var before = Effects;
        session.Do(Wording.Same(name), edit);
        if (ReferenceEquals(before, Effects))
        {
            throw new InvalidOperationException($"「{name}」は何も変えませんでした。");
        }
    }

    /// <summary>What モデル単位で設定保存 writes for an object of the main screen.</summary>
    public void SaveEffects(string file, string id) =>
        EffectFiles.Save(file, EffectEdits.EmdOf(new ProjectContent(Document, Effects), EmmTab.MainName, id, Path.GetDirectoryName(file)!));

    public void Undo() => session.Undo();

    public void Redo() => session.Redo();

    /// <summary>Another frame, and a model or, without one, カメラ編.</summary>
    public void At(int frame, int? model)
    {
        session.WorkOn(model);
        session.GoTo(frame);
    }

    /// <returns>Its place. When a number was free before others, theirs are different now: see <see cref="Find"/>.</returns>
    public int AddModel(string file)
    {
        Do("モデル読込", d => ModelEdits.AddModel(d, file, ModelLoader.Load(file)));
        return Document.View.SelectedModel;
    }

    /// <summary>The place of the model with this file name.</summary>
    public int Find(string file) => Document.Models.Select(m => Path.GetFileName(m.File.Text)).ToList().IndexOf(Path.GetFileName(file)) is >= 0 and var place ? place
        : throw new ArgumentException($"「{Path.GetFileName(file)}」というモデルがありません。");

    /// <param name="file">An .x, or a .vac that says where its .x belongs.</param>
    public int AddAccessory(string file)
    {
        VacData? place = null;
        if (Path.GetExtension(file).Equals(".vac", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(file);
            place = VacReader.Read(stream);
        }

        var shape = ModelLoader.Load(place is null ? file : Path.Combine(Path.GetDirectoryName(file)!, place.File));
        Do("アクセサリ読込", d => ModelEdits.AddAccessory(d, file, shape, place));
        return Document.AccessoryPanel.Selected;
    }

    public int Bone(int model, string name) => Document.Models[model].BoneNames.Select(b => b.Text).ToList().IndexOf(name) is >= 0 and var bone ? bone : throw new ArgumentException($"「{name}」というボーンがありません。");

    public PmmBoneRef Place(int model, string bone) => new(Document.Models[model].Number, Bone(model, bone));

    /// <summary>Goes to the frame, sets the bone and registers it.</summary>
    public void Pose(int model, int frame, string bone, Vector3 move = default, Vector3 degrees = default)
    {
        At(frame, model);
        var place = Bone(model, bone);
        session.Do(Wording.Same("ボーン"), d => PoseEdits.SetBone(d, model, place, move, Turn(degrees)));
        Do("登録", d => KeyEdits.Register(d, [new TrackRef(TrackKind.Bone, model, place)], frame, Usual));
    }

    public void Face(int model, int frame, string morph, float weight)
    {
        At(frame, model);
        var place = Document.Models[model].MorphNames.Select(m => m.Text).ToList().IndexOf(morph);
        if (place < 0)
        {
            throw new ArgumentException($"「{morph}」という表情がありません。");
        }

        session.Do(Wording.Same("表情"), d => PoseEdits.SetMorph(d, model, place, weight));
        Do("登録", d => KeyEdits.Register(d, [new TrackRef(TrackKind.Morph, model, place)], frame, Usual));
    }

    public void Ik(int model, int frame, string bone, bool isOn)
    {
        At(frame, model);
        var place = Document.Models[model].IkBones.IndexOf(Bone(model, bone));
        session.Do(Wording.Same("ＩＫ"), d => ModelEdits.SetIk(d, model, place, isOn));
        Display(model, frame);
    }

    public void Display(int model, int frame) => Do("登録", d => KeyEdits.Register(d, [new TrackRef(TrackKind.Display, model, 0)], frame, Usual));

    /// <summary>One curve for the keys of a bone.</summary>
    public void Curve(int model, string bone, int from, int to, CurveTarget target, KeyCurve curve)
    {
        At(from, model);
        session.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, model, Bone(model, bone))], from, to, SelectMode.Only));
        Do("補間曲線", d => CurveEdits.Set(d, target, curve));
    }

    /// <summary>The keys of a bone also for the one on the other side: copy, and 反転ペースト at the same frame.</summary>
    public void Mirror(int model, string bone, int from, int to)
    {
        At(from, model);
        session.Select(d => KeySelection.Keys(d, [new TrackRef(TrackKind.Bone, model, Bone(model, bone))], from, to, SelectMode.Only));
        var keys = KeyClipboard.Copy(Document);
        Do("反転ペースト", d => keys.Paste(d, from, PasteKind.Mirrored));
    }

    /// <summary>What モーションデータ保存 writes when all keys are selected.</summary>
    public VmdData Motion(int? model)
    {
        At(0, model);
        session.Select(d => KeyRanges.SelectAll(d, track => model is null ? track.Kind is TrackKind.Camera or TrackKind.Light or TrackKind.SelfShadow : track.Owner == model));
        return model is { } its ? MotionFiles.SaveMotion(Document, its) : MotionFiles.SaveCamera(Document);
    }

    /// <summary>At the frame of now, as モーションデータ読込 does.</summary>
    public void Load(VmdData motion, int? model)
    {
        var frame = Document.Settings.CurrentFrame;
        At(frame, model);
        Do("モーション読込", d => model is { } its ? MotionFiles.LoadMotion(d, its, motion, frame, _notes) : MotionFiles.LoadCamera(d, motion, frame));
    }

    /// <summary>Hangs a bone on a bone of another model.</summary>
    /// <param name="stays">フレーム登録: it stays where it is and gets the values for that.</param>
    public void Hang(int model, int frame, string bone, PmmBoneRef parent, bool stays)
    {
        At(frame, model);
        var pose = stays ? Picture() : null;
        Do("外部親", d => ModelEdits.SetParent(d, model, Bone(model, bone), parent, pose, Usual));
    }

    public void Camera(int frame, Vector3 target, float distance, Vector3 degrees, int viewAngle)
    {
        At(frame, null);
        session.Do(Wording.Same("カメラ"), d => SceneEdits.SetCamera(d, new PmmCameraNow(target, new Vector3(0, 0, -distance), degrees * SceneEdits.Degree, false, d.CameraNow.Follow), viewAngle));
        Register(TrackKind.Camera, frame);
    }

    /// <summary>All numbers of the camera become 0 when it begins to follow, as in MMD; then it is pulled back.</summary>
    public void CameraFollows(int frame, PmmBoneRef bone, Vector3 beside)
    {
        At(frame, null);
        session.Do(Wording.Same("カメラ追従"), d => SceneEdits.Follow(d, bone, default));
        session.Do(Wording.Same("カメラ"), d => SceneEdits.ChangeCamera(d, now => now with { Position = beside }));
        Register(TrackKind.Camera, frame);
    }

    /// <param name="place">Where it looks then.</param>
    public void CameraIsFree(int frame, Vector3 place)
    {
        At(frame, null);
        session.Do(Wording.Same("カメラ追従"), d => SceneEdits.Follow(d, PmmBoneRef.None, place));
        Register(TrackKind.Camera, frame);
    }

    /// <param name="color">0 to 255 each, as on the panel.</param>
    public void Light(int frame, Vector3 color, Vector3 direction)
    {
        At(frame, null);
        session.Do(Wording.Same("照明"), d => SceneEdits.SetLight(d, new PmmLightNow(color / 256, direction)));
        Register(TrackKind.Light, frame);
    }

    public void Shadow(int frame, int mode, int range)
    {
        At(frame, null);
        session.Do(Wording.Same("セルフ影"), d => SceneEdits.SetSelfShadow(d, mode, SceneEdits.ShadowDistance(range)));
        Register(TrackKind.SelfShadow, frame);
    }

    public void Gravity(int frame, float strength, Vector3 direction, int? noise = null)
    {
        At(frame, null);
        session.Do(Wording.Same("重力"), d => SceneEdits.SetGravity(d, new PmmGravityNow(strength, noise ?? 0, direction, noise is not null)));
        Register(TrackKind.Gravity, frame);
    }

    public void Accessory(int accessory, int frame, Func<PmmAccessoryKey, PmmAccessoryKey> change)
    {
        At(frame, null);
        session.Do(Wording.Same("アクセサリ"), d => SceneEdits.SetAccessory(d, accessory, change(d.Accessories[accessory].Now)));
        Register(TrackKind.Accessory, frame, accessory);
    }

    public static Quaternion Turn(Vector3 degrees) => Quaternion.CreateFromYawPitchRoll(degrees.Y * SceneEdits.Degree, degrees.X * SceneEdits.Degree, degrees.Z * SceneEdits.Degree);

    private void Register(TrackKind kind, int frame, int owner = 0) => Do("登録", d => KeyEdits.Register(d, [new TrackRef(kind, owner, 0)], frame, Usual));

    /// <summary>Where all bones are now, without physics.</summary>
    private PoseState Picture()
    {
        var file = Path.Combine(mmd, "作品.pmm");
        var project = Project.Create(file, Document, new AssetLocator(mmd, file));
        var frame = Document.Settings.CurrentFrame;
        project.Solve(frame, PoseSource.Now);
        var keeper = new PoseKeeper();
        var state = new FrameState { Camera = new Camera(Vector3.Zero, 45, Vector3.Zero, 0.5f, 1), Light = new Light(-Vector3.UnitY, Vector3.One), Objects = [], Width = 1280, Height = 720 };
        keeper.Take(project, state, frame, 1);
        return keeper.Pose!;
    }
}
