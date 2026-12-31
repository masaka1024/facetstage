using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>Motions, poses, sounds, what is behind the scene, and dropped files.</content>
internal static partial class Texts
{
    // Steps of undo
    public static Wording LoadingMotion { get; } = new("モーションデータの読込", "load motion data");
    public static Wording LoadingPose { get; } = new("ポーズデータの読込", "load pose data");
    public static Wording LoadingSound { get; } = new("WAVファイルの読込", "load WAV file");
    public static Wording LoadingFilm { get; } = new("背景AVIの読込", "load background AVI");
    public static Wording MovingFilm { get; } = new("背景AVIの移動", "move background AVI");
    public static Wording ResizingFilm { get; } = new("背景AVIの大きさの変更", "resize background AVI");
    public static Wording LoadingPicture { get; } = new("背景画像の読込", "load background picture");
    public static Wording MovingPicture { get; } = new("背景画像の移動", "move background picture");
    public static Wording ResizingPicture { get; } = new("背景画像の大きさの変更", "resize background picture");

    // The windows for files
    public static string MotionTitle => Say("モーションデータ読込", "load motion data");
    public static string SaveMotionTitle => Say("モーションデータ保存", "save motion data");
    public static string MotionFilter => Say("モーションデータ（*.vmd）|*.vmd", "motion data (*.vmd)|*.vmd");
    public static string PoseTitle => Say("ポーズデータ読込", "load pose data");
    public static string SavePoseTitle => Say("ポーズデータ保存", "save pose data");
    public static string PoseFilter => Say("ポーズデータ（*.vpd）|*.vpd", "pose data (*.vpd)|*.vpd");
    public static string SoundFileTitle => Say("WAVファイル読込", "load WAV file");
    public static string SoundFilter => Say("WAVファイル（*.wav）|*.wav", "WAV files (*.wav)|*.wav");
    public static string BackdropFilmTitle => Say("背景AVIファイル読込", "load background AVI file");
    public static string BackdropFilmFilter => Say("AVIファイル（*.avi）|*.avi", "AVI files (*.avi)|*.avi");
    public static string BackdropPictureTitle => Say("背景画像ファイル読込", "load background picture file");
    public static string BackdropPictureFilter => Say("画像ファイル（*.bmp;*.jpg;*.jpeg;*.png）|*.bmp;*.jpg;*.jpeg;*.png", "picture files (*.bmp;*.jpg;*.jpeg;*.png)|*.bmp;*.jpg;*.jpeg;*.png");

    public static string PoseNeedsModel => Say("ポーズは、モデルに付けます。モデル編にして、モデルを選んでから読み込んでください。", "A pose is for a model. Please go to the model mode, choose a model and load it then.");

    // Why a dropped file cannot come now
    public static string WhilePlaying => Say("再生中は、読み込めません。再生を止めてから、もう一度落としてください。", "Files cannot be loaded while playing. Please stop and drop them again.");
    public static string WhileReading => Say("ほかのファイルの読み込みが終わってから、もう一度落としてください。", "Another file is being read. Please drop them again when that is finished.");
    public static string WhileExporting => Say("書き出しが終わってから、もう一度落としてください。", "Please drop them again when writing the video or picture is finished.");
    public static string WhileDragging => Say("ほかの操作が終わってから、もう一度落としてください。", "Please drop them again when the other operation is finished.");
    public static string WithoutProject => Say("先に、作品を開くか、「新規」で作ってください。", "Please open a project first, or make one with \"new\".");

    /// <summary>The words of MMD, in the way that they were recorded.</summary>
    /// <param name="model">As the file has it.</param>
    public static string AskMotionOfAnother(string model) => Say(
        $"このファイルは {(model.Length > 0 ? model : "名前のないモデル")}用のモーションデータです{Break}同じボーン名のモーションのみを取り込む事になります{Break}{Break}続行しますか？",
        $"This file is motion data for {(model.Length > 0 ? $"\"{model}\"" : "a model without a name")}.{Break}Only the motion of bones with the same names will be loaded.{Break}{Break}Continue?");

    public static string AskSavingWithout(IReadOnlyList<string> lost) => Say(string.Join(Break, lost) + $"{Break}{Break}このまま保存しますか？", string.Join(Break, lost) + $"{Break}{Break}Save it like this?");

    public static string IsSaved(string name) => Say($"「{name}」に保存しました。", $"Saved as \"{name}\".");

    /// <inheritdoc cref="Edit.ModelEdits.CheckFile"/>
    public static string IsOnAnotherPc(string file) => Say(
        $"「{file}」は、ネットワークの場所（\\\\で始まる場所）にあります。安全のため、この場所のファイルは開きません。"
        + "このPCにコピーするか、共有フォルダーにドライブ文字を割り当てて、そこから読み込んでください。読み込みませんでした。",
        $"\"{file}\" is on a network place (one that begins with \\\\). For safety, files there are not opened. "
        + "Please copy it to this PC, or give the shared folder a drive letter and load it from there. It was not loaded.");

    /// <summary>Each in its marks, for what follows.</summary>
    public static string QuotedAll(IEnumerable<string> names) => string.Join(Say("", ", "), names.Select(Quoted));

    /// <param name="names">As <see cref="QuotedAll"/> gives them; so in all of the following.</param>
    public static string NotDropped(string names, string reason) => Say($"{names}は、読み込みませんでした。{reason}", $"Not loaded: {names}. {Details(reason)}");

    public static string UnknownDropped(string names) => Say(
        $"{names}は、読み込めません。落とせるのは、PMM、PMD、PMX、X、VAC、VMD、VPD、WAV、AVI、BMP、JPG、PNGのファイルです。フォルダーは落とせません。",
        $"These cannot be loaded: {names}. You can drop files of the types PMM, PMD, PMX, X, VAC, VMD, VPD, WAV, AVI, BMP, JPG and PNG, but no folders.");

    public static string DroppedBesideProject(string names) => Say($"作品を開くときは、作品だけを開きます。{names}は、読み込んでいません。", $"When a project is opened, only the project is opened. Not loaded: {names}.");

    public static string DroppedAfter(string failed, string names) => Say($"「{failed}」を読み込まなかったので、残りの{names}も読み込んでいません。", $"\"{failed}\" was not loaded, so the rest was not loaded either: {names}.");

    public static string DroppedBeforeOpening(string names) => Say($"別の作品を開く操作をしたので、{names}は読み込んでいません。", $"Another project is being opened, so these were not loaded: {names}.");
}
