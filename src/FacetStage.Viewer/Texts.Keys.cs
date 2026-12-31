using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>What is said about copying keys and changing many of them at once. The names of the small windows and of what is in them are those that MMD has.</content>
internal static partial class Texts
{
    /// <summary>More names than that nobody reads, and the notice would take the place of the picture.</summary>
    private const int NamesAtMost = 12;

    public static Wording PastingKeys { get; } = new("キーのペースト", "paste keys");
    public static Wording PastingKeysMirrored { get; } = new("キーの反転ペースト", "paste keys reversed");
    public static Wording PastingKeysToFrame { get; } = new("別フレームへのペースト", "paste to different frame");
    public static Wording ScalingRange { get; } = new("時間の拡大縮小", "expand time");
    public static Wording InsertingFrame { get; } = new("空フレームの挿入", "insert frame line");
    public static Wording RemovingFrame { get; } = new("列フレームの削除", "delete frame line");
    public static Wording InsertingMorphFrame { get; } = new("空フレームの挿入（表情か照明）", "insert frame line (facial or light)");
    public static Wording RemovingMorphFrame { get; } = new("列フレームの削除（表情か照明）", "delete frame line (facial or light)");
    public static Wording RemovingNeedless { get; } = new("不要フレームの削除", "delete unused frames");
    public static Wording CorrectingBones { get; } = new("ボーンの位置と角度の補正", "correct position and angle of bones");
    public static Wording CorrectingMorphs { get; } = new("表情の大きさの補正", "correct weight of facial expressions");
    public static Wording CorrectingCamera { get; } = new("カメラの位置と角度の補正", "correct position and angle of the camera");
    public static Wording AddingBias { get; } = new("センター位置バイアスの付加", "apply center position bias");
    public static Wording EnteringNumbers { get; } = new("数値入力", "numeric input");
    public static Wording ZeroingAngles { get; } = new("角度0化", "initialize angles");
    public static Wording ConvertingPhysics { get; } = new("物理ON/OFFの変換", "change physics ON/OFF");

    public static string NothingToCopy => Say("キーを選んでいないので、何もコピーしませんでした。前にコピーしたキーは、そのまま残っています。", "No keys are selected, so nothing was copied. The keys copied before are still there.");
    public static string NoKeyChosen => Say("先に、変えたいキーを選んでください。何も変えませんでした。", "Please select the keys to change first. Nothing was changed.");
    public static string NothingToMove => Say("このフレームより後に動かすキーがないので、何も変えませんでした。", "There are no keys to move after this frame, so nothing was changed.");
    public static string NothingToScale => Say("この範囲と倍率では、動くキーがありません。何も変えませんでした。", "With this range and factor no key moves. Nothing was changed.");
    public static string NothingToBias => Say("選んだキーの中に、位置を動かせるボーンのキーがありません。何も変えませんでした。", "None of the selected keys belongs to a bone that can move. Nothing was changed.");

    public static string NoPhysicsBones => Say("このモデルには、物理で動くボーンがありません。選択は変えませんでした。", "This model has no bones that are moved by physics. The selection was not changed.");
    public static string NoPhysicsKeyIsOn => Say(
        "このモデルの、物理で動くボーンのキーは、全部「物理OFF」です。物理ONのキー(X印)がないので、キーは選ばれていません。",
        "In this model all keys of the bones that are moved by physics are \"physics OFF\". There are no physics ON keys (X mark), so no keys are selected.");
    public static string NoPhysicsKeyChosen => Say("先に、物理で動くボーンのキーを選んでください。何も変えませんでした。", "Please select keys of bones that are moved by physics first. Nothing was changed.");
    public static string AlreadyConverted => Say("選んだキーは、もうその状態です。何も変えませんでした。", "The selected keys are like that already. Nothing was changed.");

    // MMD's small windows
    public static string BoneNumbersTitle => Say("数値入力(ボーン)", "numeric input(bone)");
    public static string CameraNumbersTitle => Say("数値入力(カメラ)", "numeric input(camera)");
    public static string ConvertTitle => Say("物理ON/OFFフレーム変換", "change physics ON/OFF frame");
    public static string ConvertNote => Say("選択されたフレームポイントのうち、物理影響ボーンのフレームを全てこの状態にします。", "Among the selected frame points, all those of bones moved by physics get this state.");
    public static string ConvertTo => Say("物理", "physics");
    public static string PhysicsOn => Say("ON (X印)", "ON (X mark)");
    public static string PhysicsOff => Say("OFF", "OFF");
    public static string ScaleTitle => Say("時間拡大(縮小)率", "expand(shrink) time");
    public static string ScaleFrames => Say("フレーム", "frames");
    public static string ScaleFactor => Say("倍率", "factor");
    public static string ScaleBones => Say("ボーン", "bone");
    public static string ScaleMorphs => Say("表情", "facial");
    public static string ScaleDisplay => Say("表示・IK・外観", "disp/IK/OP");
    public static string ScaleCamera => Say("カメラ", "camera");
    public static string ScaleLight => Say("照明", "light");
    public static string ScaleOthers => Say("セルフ影・重力・アクセサリ", "self shadow/gravity/accessory");
    public static string BoneCorrectionTitle => Say("ﾎﾞｰﾝﾌﾚｰﾑ位置角度補正", "multiply of bone position-angle");
    public static string MorphCorrectionTitle => Say("表情大きさ補正", "multiply of facial expression");
    public static string CameraCorrectionTitle => Say("ｶﾒﾗﾌﾚｰﾑ位置角度補正", "multiply of camera position-angle");
    public static string BiasTitle => Say("バイアス付加", "apply bias");
    public static string BonePlace => Say("ボーン位置", "bone place");
    public static string CameraCentre => Say("カメラ中心", "camera");
    public static string Angle => Say("角度", "angle");
    public static string Weight => Say("大きさ", "degree");
    public static string Distance => Say("距離", "dist");
    public static string ViewAngle => Say("視野角", "view angle");
    public static string Times => Say("×", "×");
    public static string Plus => Say("＋", "+");
    public static string NeedlessTitle => Say("不要ポイントの削除", "delete unused points");
    public static string AskedForSomethingElse => Say(
        "数を入れているあいだに、作品か選択が変わりました。入れた数は使わず、何も変えませんでした。もう一度やり直してください。",
        "The project or the selection changed while you were typing. The numbers were not used and nothing was changed. Please try again.");
    public static string AnsweredForSomethingElse => Say("答えているあいだに、作品か選択が変わりました。何も変えませんでした。もう一度やり直してください。", "The project or the selection changed while you were answering. Nothing was changed. Please try again.");
    public static string NothingMarked => Say("少なくとも1つに、印を付けてください。", "Please check at least one.");

    public static readonly string[] Axes = ["X", "Y", "Z"];

    /// <summary>As the menu calls them.</summary>
    public static Wording Lips { get; } = new("リップ", "mouth");
    public static Wording Eyes { get; } = new("目", "eye");
    public static Wording Brows { get; } = new("まゆ", "eyebrow");

    public static string PlaceOf(string axis) => Say($"位置 {axis}", $"pos {axis}");

    public static string AngleOf(string axis) => Say($"角度(°) {axis}軸", $"angle(°) axis {axis}");

    /// <summary>MMD goes on with 表情フレームの変更は元に戻せません, which is not so here.</summary>
    /// <param name="kind">リップ, 目 or まゆ.</param>
    public static string AskRemovingMorphs(string kind) => Say($"{kind}のフレームを全て削除します{Environment.NewLine}{Environment.NewLine}よろしいですか？", $"Delete all {kind} frames of this model?");

    public static Wording RemovingMorphs(Wording kind) => Wording.Of(() => Say($"{kind}フレームの削除", $"delete {kind} frames"));

    public static string NoMorphKeys(string kind) => Say($"このモデルには、消す{kind}のフレームがありません。何も変えませんでした。", $"This model has no {kind} frames to delete. Nothing was changed.");

    public static string NeedlessRemoved(int count) => Say($"{count}個のポイントを削除しました", count == 1 ? "1 point was deleted." : $"{count} points were deleted.");

    public static string FieldName(string row, string mark) => mark.Length == 0 ? row : $"{row} {mark}";

    public static string WrongField(string name, decimal least, decimal most, bool isWhole) => Say(
        $"「{name}」には、{least.ToString("0.####")}から{most.ToString("0.####")}までの{(isWhole ? "整数" : "数")}を入れてください。",
        $"\"{name}\" needs {(isWhole ? "a whole number" : "a number")} from {least.ToString("0.####")} to {most.ToString("0.####")}.");

    /// <param name="names">Rows that the model does not have, or of which nobody can say which they are there.</param>
    public static string NotPasted(IReadOnlyCollection<string> names) => NotPasted("このモデル", "行", "rows", "this model", names);

    public static string AccessoriesNotPasted(IReadOnlyCollection<string> names) => NotPasted("この作品", "アクセサリのキー", "keys of accessories", "this project", names);

    public static string PosesNotPasted(IReadOnlyCollection<string> names) => NotPasted("このモデル", "ボーンのポーズ", "poses of bones", "this model", names);

    /// <param name="names">Rows with a key that followed a bone, or hung on one, that is not here.</param>
    public static string FollowsNothing(IReadOnlyCollection<string> names) => Say(
        $"キーが追っていたボーンや親が、この作品にありません。次の行のキーは、何も追わないものとして貼り付けたので、位置や向きがずれることがあります。{Named(names)}",
        $"Bones or parents that the keys followed are not in this project. The keys of the following rows were pasted without them, so their place or direction may be off: {Named(names)}");

    private static string NotPasted(string where, string what, string things, string place, IReadOnlyCollection<string> names) => Say(
        $"{where}にないか、名前からは1つに決められない{names.Count}個の{what}は、貼り付けませんでした。{Named(names)}",
        $"Not pasted, as they are not in {place} or their names can mean several: {names.Count} {things}. {Named(names)}");

    private static string Named(IReadOnlyCollection<string> names) => $"{QuotedAll(names.Take(NamesAtMost))}{(names.Count > NamesAtMost ? Say("ほか", " and others") : "")}";
}
