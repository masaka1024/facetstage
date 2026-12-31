using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>The row below the picture, the notice above it, the question for MMD's folder, and what went wrong. The command line says some of the last, too.</content>
internal static partial class Texts
{
    // The row to play with
    public static string PlayText => Say("再生", "play");
    public static string StopText => Say("停止", "stop");
    public static string NoWarnings => Say("警告なし", "no warnings");
    public static string PlayBarName => Say("操作", "controls");
    public static string FirstLabel => Say("開始", "from");
    public static string LastLabel => Say("終了", "to");
    public static string PlayName => Say("再生と停止", "play and stop");
    public static string PlayTip => Say("再生または停止（Pキー、スペースキー）", "Play or stop (P key, Space)");
    public static string SliderName => Say("フレームの位置", "position");
    public static string SliderTip => Say("見たいフレームへ動かします", "Move to the frame that you want to see");
    public static string FirstName => Say("開始フレーム", "first frame");
    public static string FirstTip => Say("再生を始めるフレーム。くり返すときは、ここへ戻ります", "The frame where playing begins. When repeating, playing goes back to it");
    public static string LastName => Say("終了フレーム", "last frame");
    public static string LastTip => Say("再生を終えるフレーム。0にすると、最後まで再生します", "The frame where playing ends. With 0 everything is played");
    public static string RepeatName => Say("くり返し", "repeat");
    public static string RepeatTip => Say("終わりまで来たら、開始フレームから再生し続けます", "At the end, go on playing from the first frame");
    public static string FromShownMark => Say("ﾌﾚ･ｽﾀｰﾄ", "from frame");
    public static string FromShownName => Say("フレーム・スタート", "play from the current frame");
    public static string FromShownTip => Say("開始フレームではなく、今見えているフレームから再生します", "Play from the frame shown now instead of the first frame");
    public static string StaysMark => Say("ﾌﾚ･ｽﾄｯﾌﾟ", "stop frame");
    public static string StaysName => Say("フレーム・ストップ", "stay on the frame where playing stops");
    public static string StaysTip => Say("止めたときに、そのフレームに残ります。オフのときは、再生する前のフレームへ戻ります", "Stay on the frame where playing was stopped. When off, go back to the frame from before");
    public static string SoundName => Say("音", "sound");
    public static string SoundTip => Say("音を出します", "Play the sound");
    public static string WarningsTip => Say("見つからないファイルなどの一覧を、出したり隠したりします", "Show or hide the list of missing files and other warnings");

    // The notice
    public static string NoticeName => Say("お知らせ", "notice");
    public static string GiveUpButton => Say("やめる", "Cancel");
    public static string CloseButton => Say("閉じる", "Close");

    /// <summary>In a box of Windows, whose own button would be in the language of Windows. As Windows writes it.</summary>
    public static string CloseBoxButton => Say("閉じる(&C)", "Close");

    // The panels
    public static string FollowButton => Say("追従", "track");
    public static string LookAtModelButton => Say("モデル", "model");
    public static string LookAtBoneButton => Say("ボーン", "bone");
    public const string FoldMark = "－", UnfoldMark = "＋";

    public static string CurveName => Say("補間曲線", "interpolation curve");
    public static string CurveTargetName => Say("曲線の種類", "kind of curve");
    public static string ModelListName => Say("モデルの一覧", "list of models");
    public static string IkListName => Say("IKの一覧", "list of IK");
    public static string EyePart => Say("目", "eyes");
    public static string LipPart => Say("リップ", "mouth");
    public static string BrowPart => Say("まゆ", "brow");
    public static string OtherPart => Say("その他", "other");
    public static string PlaceLabel => Say("位置", "bone place");
    public static string AngleLabel => Say("角度", "angle");

    /// <summary>As models name it.</summary>
    public const string CentreBone = "センター";

    // The question for MMD's folder
    public static string MmdFolderName => Say("MMDのフォルダー", "MMD folder");
    public static string BrowseButton => Say("参照(&B)…", "browse(&B)…");
    public static string AcceptButton => Say("決定", "OK");
    public static string NotNowButton => Say("あとで", "Later");
    public static string MmdFound => Say("MMDが見つかりました。", "MMD was found.");
    public static string BrowseTitle => Say("MikuMikuDance.exe があるフォルダー", "The folder that has MikuMikuDance.exe");
    public static string MmdFolderTitle => Say($"MMDのフォルダー - {ProgramName.Shown}", $"MMD folder - {ProgramName.Shown}");
    public static string AskMmdFolder => Say(
        $"""
        MikuMikuDance（MMD）のフォルダーを教えてください。

        PMMファイルが使うモデルや曲を、このフォルダーから探します。{ProgramName.Shown}が、フォルダーの中身を変えることはありません。
        「MikuMikuDance.exe」があるフォルダーを選びます。
        """,
        $"""
        Please choose the folder of MikuMikuDance (MMD).
        Models and songs of PMM files are looked for in it. {ProgramName.Shown} changes nothing there.
        Choose the folder that has "MikuMikuDance.exe".
        """);

    public static string NoFolder => Say("フォルダーを選んでください。", "Please choose a folder.");
    public static string FolderIsMissing => Say("このフォルダーはありません。", "This folder does not exist.");

    // What went wrong
    public static string NoSoundDevice => Say("音を出す装置が使えないため、音なしで再生します。", "No sound device can be used, so it plays without sound.");
    public static string AnyFile => Say("ファイル", "The file");
    public static string BadPath => Say("ファイルやフォルダーの名前が空か、使えない名前です。", "The name of the file or folder is empty or cannot be used.");
    public static string NoMemory => Say("メモリーが足りません。", "There is not enough memory.");
    public static string Unexpected => Say("このプログラムの中で、思わぬ問題が起きました。", "Something unexpected went wrong in this program.");
    public static Wording UnexpectedLastTime { get; } = new("前回は、思わぬ問題が起きて終了しました。", "The last time, the program ended because something unexpected went wrong.");

    public static string WarningCount(int count) => Say(count > 0 ? $"警告 {count}件" : NoWarnings, count == 0 ? NoWarnings : count == 1 ? "1 warning" : $"{count} warnings");

    /// <summary>In the titles of the panels; a folded one has no room for it.</summary>
    private static string Manipulation => Say("操作", " manipulation");

    /// <summary>The title of a folded panel. Japanese letters stand one below the other; an English line is turned as a whole, by <see cref="TurnedLabel"/>.</summary>
    public static string Upright(string title) =>
        title.Replace(Manipulation, "") is var bare && Speech.IsEnglish ? bare : string.Join(Environment.NewLine, bare.Select(letter => letter == 'ー' ? '｜' : letter));

    public static string ListOf(IEnumerable<string> warnings) => string.Join(Environment.NewLine, warnings.Select(warning => Dot + Details(warning)));

    public static string NotInFolder(string file) => Say($"このフォルダーには {file} がありません。", $"This folder has no {file}.");

    public static string NoDataFolder(string name) => Say($"このフォルダーには {name} フォルダーがありません。MMDを展開し直すと直ることがあります。", $"This folder has no {name} folder. Unpacking MMD again may help.");

    public static string NameOf(Edit.CurveTarget target) => target switch
    {
        Edit.CurveTarget.X => Say("Ｘ移動", "x axis move"),
        Edit.CurveTarget.Y => Say("Ｙ移動", "y axis move"),
        Edit.CurveTarget.Z => Say("Ｚ移動", "z axis move"),
        Edit.CurveTarget.Rotation => Say("回　転", "rotation"),
        Edit.CurveTarget.Distance => Say("距　離", "distance"),
        Edit.CurveTarget.ViewAngle => Say("視野角", "view angle"),
        _ => Say("すべて", "all"),
    };

    /// <param name="axis">X, Y or Z.</param>
    public static string OfAxis(string name, char axis) => Say($"{name}{axis}", $"{name} {axis}");

    public static string WeightName(string part) => Say($"{part}の量", $"weight of {part}");

    public static string SliderOf(string part) => Say($"{part}のつまみ", $"slider of {part}");

    public static string MorphBefore(string part) => Say($"{part}の前の表情", $"previous facial expression of {part}");

    public static string MorphAfter(string part) => Say($"{part}の次の表情", $"next facial expression of {part}");

    public static string WrongNumber(float least, float most) => Say(
        most < 1e6f ? $"{least}から{most}までの数を入れてください。前の数のままにしました。" : "正しい数ではないか、大きすぎます。前の数のままにしました。",
        most < 1e6f ? $"Please enter a number from {least} to {most}. The earlier number was kept." : "This is not a correct number, or it is too large. The earlier number was kept.");

    public static string Quoted(string path) => Say($"「{path}」", $"\"{path}\"");

    /// <summary>Within an English sentence.</summary>
    private static string FileIn(string file) => file == AnyFile ? "the file" : file;

    /// <summary>Two sentences, one behind the other.</summary>
    public static string Joined(string first, string second) => Say(first + second, second.Length > 0 ? $"{first} {second}" : first);

    /// <param name="file">As <see cref="Quoted"/> gives it, or <see cref="AnyFile"/>; so in all of the following.</param>
    public static string FolderOfFileIsMissing(string file) => Say($"{file}のフォルダーがありません。", $"The folder of {FileIn(file)} is missing.");

    public static string IsMissing(string file) => Say($"{file}がありません。", $"{file} is missing.");

    public static string IsFolder(string file) => Say($"{file}はフォルダーです。ファイルの名前を指定してください。", $"{file} is a folder. Please give the name of a file.");

    public static string IsReadOnly(string file) => Say($"{file}は書き込みが禁止されています（読み取り専用）。", $"{file} is write-protected (read-only).");

    public static string NoRights(string file) => Say($"{file}を読み書きする権限がありません。", $"You have no permission to read or write {FileIn(file)}.");

    public static string IsInUse(string file) => Say($"{file}は、別のプログラムが使用中です。", $"{file} is in use by another program.");

    public static string DiskIsFull(string file) => Say($"{file}を書き込む空きが、ディスクにありません。", $"There is no space left on the disk to write {FileIn(file)}.");

    public static string MoreInLog(string log) => Say($"詳しい内容は「{log}」にあります。", $"See \"{log}\" for details.");

    public static string ProgramEnds(string error) => Say($"{error}{Environment.NewLine}{ProgramName.Shown}を終了します。", $"{Details(error)}{Environment.NewLine}{ProgramName.Shown} will close.");

    public static string WrongStart(string error) => Say($"起動のときの指定が違います。{error}", $"The program was started with a wrong argument. {Details(error)}");
}
