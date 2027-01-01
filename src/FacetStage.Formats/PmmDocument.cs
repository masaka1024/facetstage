using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>
/// An MMD project as its file says it; PMMの形式.md describes the layout. Coordinates and angles (radians) are the file's own
/// values. Every track begins with the key that MMD always has, normally at frame 0, and is in the order of the frames.
/// </summary>
public sealed record PmmDocument
{
    /// <summary>1 for "0001" (before MMD 9), 2 for "0002".</summary>
    public required int Version { get; init; }

    public required PmmView View { get; init; }

    /// <summary>
    /// All models of the file in its order, also those whose file is missing (<see cref="PmmModel.Data"/> is null): so the
    /// positions stay what they are. For the numbers in a <see cref="PmmBoneRef"/> use <see cref="FindModel"/>.
    /// </summary>
    public required ImmutableArray<PmmModel> Models { get; init; }

    /// <summary>All accessories in the order of the file. Whether their files exist is not looked at.</summary>
    public required ImmutableArray<PmmAccessory> Accessories { get; init; }

    public required PmmAccessoryPanel AccessoryPanel { get; init; }

    public required ImmutableArray<PmmCameraKey> Camera { get; init; }
    public required PmmCameraNow CameraNow { get; init; }
    public required ImmutableArray<PmmLightKey> Light { get; init; }
    public required PmmLightNow LightNow { get; init; }
    public required ImmutableArray<PmmGravityKey> Gravity { get; init; }
    public required PmmGravityNow GravityNow { get; init; }
    public required ImmutableArray<PmmSelfShadowKey> SelfShadow { get; init; }
    public required PmmSettings Settings { get; init; }

    /// <summary>What was found in the file but is not understood. <see cref="PmmWriter"/> writes that of version 0002 back. A new project can leave it empty: then the start values of MMD count.</summary>
    public required ImmutableArray<PmmUnknown> Unknown { get; init; }

    /// <summary>What is normal but worth knowing, such as settings that an old file does not contain.</summary>
    public required ImmutableArray<string> Notes { get; init; }

    /// <summary>Messages for the user: what is missing or damaged.</summary>
    public required ImmutableArray<string> Warnings { get; init; }

    /// <summary>Those of <see cref="Warnings"/> about what stands in the file and is not in this project: it is gone when the project is written over that file.</summary>
    public ImmutableArray<string> Losses { get; init; } = [];

    /// <summary>Goes from edit to edit. Compared by its place in memory alone, so it says nothing about what is in the project.</summary>
    private readonly object _origin = new();

    /// <summary>Whether both were made from the same document by edits, however much these have changed. Another one that was read from the same file, or a new one, is another.</summary>
    public bool IsOfSameProject(PmmDocument other) => _origin == other._origin;

    /// <summary>Goes from edit to edit, until a model is put somewhere at once. Compared as <see cref="_origin"/>.</summary>
    private object Placing { get; init; } = new();

    /// <summary>The same, but a model has come to its pose at once and not by moving, as with a motion out of a file: hair and clothes must not be drawn there from where they were.</summary>
    public PmmDocument PutAnew() => this with { Placing = new() };

    /// <summary>Whether <see cref="PutAnew"/> lies between the two, in either direction: also when it is undone.</summary>
    public bool IsPutAnewSince(PmmDocument other) => Placing != other.Placing;

    /// <summary>
    /// The model that a parent or the camera means by a number, or null. The model may be a missing one; then nothing else takes
    /// its place. They mean <see cref="PmmModel.Number"/> and not the position. The two differ after a model was deleted in MMD, and the recording model_delete
    /// has both that and a reference: 2 stays 2 when 1 is gone.
    /// </summary>
    public PmmModel? FindModel(int number) => Models.FirstOrDefault(m => m.Number == number);
}

/// <param name="OpenPanels">Camera, light and so on, six of them. Version 0001 lacks the last: there it is open, as in a new project of MMD.</param>
/// <param name="SelectedModel">Position, not number: see <see cref="PmmReader.PlaceOf"/>.</param>
public sealed record PmmView(
    int Width, int Height, int TimelineWidth, float ViewAngle, bool IsEditingCamera, ImmutableArray<bool> OpenPanels, int SelectedModel);

/// <summary>State of MMD's panel for accessories.</summary>
/// <param name="Selected">Position, not number: see <see cref="PmmReader.PlaceOf"/>.</param>
/// <param name="Scroll">Where its list is.</param>
public sealed record PmmAccessoryPanel(int Selected, int Scroll);

/// <summary>Bytes that nobody could explain yet, for writing them back and for research.</summary>
public sealed record PmmUnknown(string Where, int Offset, ImmutableArray<byte> Bytes)
{
    // The places in version 0002.
    internal const string Matrix = "最後の設定: 行列", Flags = "最後の設定: 旗2つ", End = "ファイルの末尾";
    internal const int MatrixSize = 64, FlagsSize = 2;

    /// <summary>All places in version 0002.</summary>
    internal static readonly ImmutableArray<string> Places = [Matrix, Flags, End];

    /// <summary>
    /// What stands in a file of version 0002 for this project, for writing and for comparing. When the project says nothing, it is what
    /// MMD 9.32 saves in a new one: the unit matrix, zeros, nothing. What an old file has means something else.
    /// </summary>
    internal static ImmutableArray<byte> InNewFile(PmmDocument document, string where) =>
        (document.Version == 1 ? null : document.Unknown.FirstOrDefault(u => u.Where == where))?.Bytes ?? where switch
        {
            Matrix => [.. Enumerable.Range(0, MatrixSize / sizeof(float)).SelectMany(i => BitConverter.GetBytes(i % 5 == 0 ? 1f : 0f))],
            Flags => [.. new byte[FlagsSize]],
            _ => [],
        };
}

/// <summary>A bone of a model of the project, the ground, or none.</summary>
/// <param name="Model">A number, not a position: see <see cref="PmmDocument.FindModel"/>.</param>
/// <param name="Bone">
/// Position in <see cref="PmmModel.BoneNames"/> of that model. NOT in the bones of <see cref="PmmModel.Data"/>, which may be a
/// newer file: go through the name. -1 is ASSUMED to mean the whole model.
/// </param>
public readonly record struct PmmBoneRef(int Model, int Bone)
{
    public static readonly PmmBoneRef None = new(-1, 0);

    /// <summary>MMD's 地面, which can be chosen as an outside parent beside なし and is another value: confirmed by the recording parent_none.</summary>
    public static readonly PmmBoneRef Ground = new(-2, 0);

    /// <summary>MMD may leave the number of a bone in it, as the recording model_delete shows.</summary>
    public bool IsNone => Model < 0 && !IsGround;

    public bool IsGround => Model == Ground.Model;

    /// <summary>Whether it means a bone, be that there or not.</summary>
    public bool IsBone => Model >= 0;
}

public abstract record PmmKey(int Frame, bool IsSelected)
{
    /// <summary>
    /// The number of the key in the file, 0 for a new one and for the first of a track. MMD numbers keys as the user sets them,
    /// not by frame. It means nothing but the order in which <see cref="PmmWriter"/> writes them; several may have the same.
    /// </summary>
    public int Place { get; init; }
}

/// <param name="Interpolation">16 bytes as stored, see <see cref="KeyCurves"/>.</param>
/// <param name="IsPhysicsOff">Confirmed by the recordings of physics_2 and physics_3; it is 0 in every key of the samples. Not in version 0001.</param>
public sealed record PmmBoneKey(
    int Frame, Vector3 Move, Quaternion Turn, ImmutableArray<byte> Interpolation, bool IsPhysicsOff, bool IsSelected) : PmmKey(Frame, IsSelected);

public sealed record PmmMorphKey(int Frame, float Weight, bool IsSelected) : PmmKey(Frame, IsSelected);

/// <param name="Ik">On or off, for each entry of <see cref="PmmModel.IkBones"/>.</param>
/// <param name="Parents">For each entry of <see cref="PmmModel.ParentableBones"/>.</param>
public sealed record PmmDisplayKey(
    int Frame, bool IsVisible, ImmutableArray<bool> Ik, ImmutableArray<PmmBoneRef> Parents, bool IsSelected) : PmmKey(Frame, IsSelected);

/// <param name="Distance">Negative in front of the model. MMD does not use it while the camera follows a bone: then it is Z of the position.</param>
/// <param name="Interpolation">24 bytes as stored, see <see cref="KeyCurves"/>.</param>
/// <param name="IsPerspectiveOff">Confirmed by the recording of camera; it is 0 in every key of the samples.</param>
/// <param name="ViewAngle">Degrees.</param>
public sealed record PmmCameraKey(
    int Frame, float Distance, Vector3 Position, Vector3 Angle, PmmBoneRef Follow, ImmutableArray<byte> Interpolation,
    bool IsPerspectiveOff, int ViewAngle, bool IsSelected) : PmmKey(Frame, IsSelected);

/// <param name="Color">0 to 1.</param>
/// <param name="Direction">As entered, not normalised.</param>
public sealed record PmmLightKey(int Frame, Vector3 Color, Vector3 Direction, bool IsSelected) : PmmKey(Frame, IsSelected);

/// <param name="Transparency">Percent, 0 is opaque. Confirmed by the recording of move_parent.</param>
/// <param name="Parent">The bone it hangs on.</param>
public sealed record PmmAccessoryKey(
    int Frame, bool IsVisible, int Transparency, PmmBoneRef Parent, Vector3 Position, Vector3 Turn, float Size, bool HasShadow,
    bool IsSelected) : PmmKey(Frame, IsSelected);

/// <param name="Strength">9.8 as on MMD's panel; the physics works with ten times that.</param>
public sealed record PmmGravityKey(int Frame, bool UsesNoise, int Noise, float Strength, Vector3 Direction, bool IsSelected) : PmmKey(Frame, IsSelected);

/// <param name="Mode">0 off, 1 mode 1, 2 mode 2.</param>
/// <param name="Distance">As stored: 0.1 minus a hundred thousandth of the number on MMD's panel.</param>
public sealed record PmmSelfShadowKey(int Frame, int Mode, float Distance, bool IsSelected) : PmmKey(Frame, IsSelected);

public sealed record PmmModel
{
    /// <summary>What a <see cref="PmmBoneRef"/> means it by.</summary>
    public required int Number { get; init; }

    public required Cp932Text Name { get; init; }
    public required Cp932Text NameEnglish { get; init; }

    /// <summary>That of the model file when <see cref="Name"/> is only what a project could have of it. Empty when nobody knows it.</summary>
    public string FullName => FullNameOf(Name, Data);

    /// <summary>The same for the user, to whom one without a name is shown as its file.</summary>
    public string ShownName => ShownNameOf(Name, File, Data);

    /// <summary>The same for the English window: that of the file, or what the project has when there is no file; and <see cref="ShownName"/> for a model without one.</summary>
    public string ShownNameEnglish => (Data?.NameEnglish ?? NameEnglish.ToShow()) is var name && !string.IsNullOrWhiteSpace(name) && name != ModelInProject.NoEnglishName ? name : ShownName;

    internal static string ShownNameOf(Cp932Text name, Cp932Text file, ModelData? data) =>
        FullNameOf(name, data) is var full && string.IsNullOrWhiteSpace(full) ? file.Text[(file.Text.LastIndexOfAny(['\\', '/']) + 1)..] : full == name.Text ? name.ToShow() : full;

    private static string FullNameOf(Cp932Text name, ModelData? data) =>
        data is { Name: { Length: > 0 } inFile } && (name.Text.Length == 0 || name == ProjectNames.OfModel(inFile) || name == ((Cp932Text)inFile).ForProject()) ? inFile : name.Text;

    /// <summary>Where the file was on the computer that saved the project.</summary>
    public required Cp932Text File { get; init; }

    /// <summary>The model itself as the caller found it; null when it is missing and must be left out.</summary>
    public required ModelData? Data { get; init; }

    /// <summary>The bones that the tracks belong to. A newer model file can have others, so look for them by name.</summary>
    public required ImmutableArray<Cp932Text> BoneNames { get; init; }

    public required ImmutableArray<Cp932Text> MorphNames { get; init; }

    /// <summary>Positions in <see cref="BoneNames"/>.</summary>
    public required ImmutableArray<int> IkBones { get; init; }

    /// <summary>What can hang on another model: positions in <see cref="BoneNames"/>, and -1 for the whole model. Version 0001 does not contain them: there they are those of the model file.</summary>
    public required ImmutableArray<int> ParentableBones { get; init; }

    /// <summary>For each bone.</summary>
    public required ImmutableArray<ImmutableArray<PmmBoneKey>> Bones { get; init; }

    /// <summary>For each morph.</summary>
    public required ImmutableArray<ImmutableArray<PmmMorphKey>> Morphs { get; init; }

    public required ImmutableArray<PmmDisplayKey> Display { get; init; }

    /// <summary>What the user sees and may have changed without setting a key.</summary>
    public required PmmModelNow Now { get; init; }

    public required int DrawOrder { get; init; }

    /// <summary>From 1. MADE UP in version 0001, which does not contain it: there it is a copy of <see cref="DrawOrder"/>.</summary>
    public required int CalculationOrder { get; init; }

    public required bool IsVisible { get; init; }
    public required bool IsAdditive { get; init; }
    public required float EdgeSize { get; init; }
    public required bool HasSelfShadow { get; init; }
    public required int LastFrame { get; init; }
    public required PmmModelPanel Panel { get; init; }
}

/// <summary>State of MMD's panels for a model.</summary>
/// <param name="SelectedBone">Position in <see cref="PmmModel.BoneNames"/>, or <see cref="NoBone"/>.</param>
/// <param name="OpenFrames">Which groups of the timeline are open, see <see cref="ModelInProject.MarkOf"/>. How many there are is what the project says of a model that is new; an old one can have fewer than its model file.</param>
public sealed record PmmModelPanel(
    int SelectedBone, ImmutableArray<int> SelectedMorphs, ImmutableArray<bool> OpenFrames, int Scroll)
{
    /// <summary>What MMD writes after 未登録選択, however many are selected then: confirmed by the recording pose_numbers.</summary>
    public const int NoBone = -1;

    /// <summary>
    /// The file says the number of <see cref="OpenFrames"/> a second time, before the names of the bones. MMD 9.32 always wrote the same in both places, and ends with an access violation
    /// when it opens a file that has 4 here and 3 there; so nobody can set it. Version 0001 has only the one behind.
    /// </summary>
    public int FrameRows => OpenFrames.IsDefault ? 0 : OpenFrames.Length;
}

public sealed record PmmModelNow(
    ImmutableArray<PmmBoneNow> Bones, ImmutableArray<float> Morphs, ImmutableArray<bool> Ik, ImmutableArray<PmmParentNow> Parents);

/// <summary>The file has three flags for each bone, in the order <paramref name="IsPhysicsOff"/>, <paramref name="IsEdited"/>, <paramref name="IsSelected"/>. The last normally agrees with <see cref="PmmModelPanel.SelectedBone"/>, but not after フレーム登録 in the window for outer parents (recording parent_none).</summary>
/// <param name="IsEdited">Changed without setting a key. Confirmed by the recording pose_numbers: MMD sets the second flag when a bone is moved and not registered, and leaves the first.</param>
/// <param name="IsPhysicsOff">As in the keys. Confirmed by the recording register_auto_off: only 左髪１, which physics moves, has it. Not in version 0001.</param>
public sealed record PmmBoneNow(Vector3 Move, Quaternion Turn, bool IsEdited, bool IsPhysicsOff, bool IsSelected);

/// <param name="From">First frame.</param>
/// <param name="To">Last frame.</param>
public sealed record PmmParentNow(int From, int To, PmmBoneRef Parent);

public sealed record PmmAccessory
{
    public required int Number { get; init; }
    public required Cp932Text Name { get; init; }

    /// <summary>A .x, or a .vac that names one.</summary>
    public required Cp932Text File { get; init; }

    /// <summary>What it looks like, for one that was put in here: so undo can bring it back when its file has gone meanwhile. Null when it is only known by <see cref="File"/>.</summary>
    public ModelData? Data { get; init; }

    public required int DrawOrder { get; init; }
    public required ImmutableArray<PmmAccessoryKey> Keys { get; init; }

    /// <summary>The values of the current frame; its frame number has no meaning.</summary>
    public required PmmAccessoryKey Now { get; init; }

    public required bool IsAdditive { get; init; }
}

/// <param name="Eye">
/// Where the camera stands before it is turned. In a file that was saved in camera mode counted from Position: Z is the distance; X and Y are normally 0, but not always: one of
/// the bundled samples has (0.1428, 0.378, -48). While a model is edited it is counted from the middle of the scene: see CameraInFile in FacetStage.Scene.
/// </param>
/// <param name="IsPerspectiveOff">Confirmed by the recording camera_register.</param>
public sealed record PmmCameraNow(Vector3 Position, Vector3 Eye, Vector3 Angle, bool IsPerspectiveOff, PmmBoneRef Follow);

public sealed record PmmLightNow(Vector3 Color, Vector3 Direction);

public sealed record PmmGravityNow(float Strength, int Noise, Vector3 Direction, bool UsesNoise);

/// <summary>
/// The rest of the project. The start values stand in for what an old file does not contain: they are those of a project that
/// MMD 9.32 saves without a change, except for <see cref="PhysicsMode"/>, which is a guess.
/// </summary>
public sealed record PmmSettings
{
    public int CurrentFrame { get; init; }

    /// <summary>
    /// The first frame that the timeline shows, how far its scroll bar goes, and which button for the bones is pressed: 0 選択, 2 none, 3 回転, 4 移動; in camera mode 2.
    /// </summary>
    public ImmutableArray<int> TimelineState { get; init; } = [0, 0, 0];

    /// <summary>Which bone the view looks at while editing.</summary>
    public int LookMode { get; init; }

    public bool Repeats { get; init; }

    /// <summary>MMD's ﾌﾚ･ｽﾀｰﾄ: playing begins at the frame that is shown, not at <see cref="PlayFrom"/>. In the file it stands behind ﾌﾚ･ｽﾄｯﾌﾟ, unlike in MMD's panel.</summary>
    public bool StartsAtShownFrame { get; init; }

    /// <summary>MMD's ﾌﾚ･ｽﾄｯﾌﾟ: the frame where playing stopped stays; without it the one from before comes back.</summary>
    public bool StaysWhereStopped { get; init; }

    /// <summary>The first frame to be played, whatever the marks say.</summary>
    public int PlayFrom { get; init; }

    /// <summary>The last one, whatever the marks say; 0 when the user typed nothing.</summary>
    public int PlayTo { get; init; }

    public bool PlaysSound { get; init; }
    public Cp932Text SoundFile { get; init; } = "";
    public PmmBackground Film { get; init; } = new("", 0, 0, 0, false);
    public PmmBackground Picture { get; init; } = new("", 0, 0, 0, false);
    public bool ShowsInformation { get; init; }
    public bool ShowsAxes { get; init; }
    public bool ShowsGroundShadow { get; init; } = true;

    /// <summary>The limit of frames per second when playing.</summary>
    public float FrameRate { get; init; } = 60;

    public int ScreenCapture { get; init; }

    /// <summary>The accessories from this position on are drawn after the models.</summary>
    public int FirstAccessoryAfterModels { get; init; }

    public float GroundShadowStrength { get; init; } = 1;
    public bool IsGroundShadowTransparent { get; init; } = true;

    /// <summary>
    /// MMD's menu 物理演算: 0 演算しない, 1 常に演算, 2 オン/オフモード, 3 トレースモード, as the menu showed with physics_0 to physics_3. The three samples have 2.
    /// </summary>
    public int PhysicsMode { get; init; } = 2;

    public bool ShowsSelfShadow { get; init; } = true;

    /// <summary>See <see cref="PmmSelfShadowKey.Distance"/>.</summary>
    public float SelfShadowDistance { get; init; } = 0.01125f;

    /// <summary>
    /// The mode that the user has chosen without a key, as <see cref="PmmSelfShadowKey.Mode"/>; null for that of the motion. The file has no place for it: MMD saves the range of now, but of the
    /// mode only the keys (light_shadow_gravity), so an unregistered one is lost with the project there and here.
    /// </summary>
    public int? SelfShadowMode { get; init; }

    /// <summary>0 to 255.</summary>
    public (int Red, int Green, int Blue) EdgeColor { get; init; }

    public bool HasBlackBackground { get; init; }
    public bool HasPhysicsFloor { get; init; } = true;
    public int FramePosition { get; init; }

    /// <summary>
    /// For each model of the project, in its order: its number, and which frames its panel shows as a range (3 when nothing was
    /// chosen). Null when a file ends without them.
    /// </summary>
    public ImmutableArray<(int Model, int Range)>? Ranges { get; init; } = [];
}

/// <summary>A film or picture behind the scene.</summary>
public sealed record PmmBackground(Cp932Text File, int X, int Y, float Size, bool IsShown);
