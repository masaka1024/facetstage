using FacetStage.Edit;
using FacetStage.Render;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <summary>What the main window and its dialogs say to the user, all in one place; the names of the commands are in another part. What saving says stands in FacetStage.Edit.</summary>
internal static partial class Texts
{
    /// <summary>What the whole program speaks, see <see cref="Speech"/>. What gives a text gives it in this one; what gives a <see cref="Wording"/> is kept and shown again after a change.</summary>
    public static Language Current
    {
        get => Speech.Current;
        set => Speech.Current = value;
    }

    public static string NewProject => Say("新しい作品", "new project");

    public static Wording DeletingKeys { get; } = new("キーの削除", "delete keys");
    public static Wording MovingKeys { get; } = new("キーの移動", "move keys");
    public static Wording RegisteringBones { get; } = new("ボーンの登録", "register bones");
    public static Wording MovingBones { get; } = new("ボーンの移動", "move bones");
    public static Wording TurningBones { get; } = new("ボーンの回転", "rotate bones");
    public static Wording MovingCamera { get; } = new("カメラの操作", "move camera");
    public static Wording ChoosingView { get; } = new("視点の変更", "change view");
    public static Wording RegisteringMorphs { get; } = new("表情の登録", "register facial expressions");
    public static string MovedPartly => Say("キーは途中まで動かしました。", "The keys were moved only part of the way.");
    public static Wording EnteringNumber { get; } = new("数値の入力", "enter number");
    public static Wording PastingPose { get; } = new("ポーズのペースト", "paste pose");
    public static Wording PastingMirrored { get; } = new("ポーズの反転ペースト", "paste pose reversed");
    public static Wording ResettingBones { get; } = new("ボーンの初期化", "reset bones");
    public static Wording ChangingMorph { get; } = new("表情の変更", "change facial expression");
    public static Wording ResettingMorphs { get; } = new("表情のリセット", "reset facial expressions");
    public static Wording RegisteringDisplay { get; } = new("表示とIKの登録", "register disp/IK");
    public static Wording ShowingModel { get; } = new("モデルの表示", "display model");
    public static Wording SwitchingShadow { get; } = new("セルフ影の切り替え", "switch self shadow");
    public static Wording SwitchingAdditive { get; } = new("加算の切り替え", "switch additive drawing");
    public static Wording SwitchingIk { get; } = new("IKの切り替え", "switch IK");
    public static Wording ChangingCurve { get; } = new("補間曲線の変更", "change interpolation curve");
    public static Wording PastingCurve { get; } = new("補間曲線のペースト", "paste interpolation curve");

    // The window
    public static string PictureName => Say("絵", "picture");
    public static string WarningsName => Say("警告の一覧", "list of warnings");
    public static string StartButton => Say("開く…", "open…");
    public static string Preparing => Say("準備中", "preparing");
    public static string RestingRate => Say("-- fps", "-- fps");
    public static string GivenUp => Say("開くのをやめました。", "Opening was cancelled.");
    public static string GivingUp => Say("やめています…", "Cancelling…");
    public static Wording IsCalculating { get; } = new("絵の計算に時間がかかっています。", "The picture is taking a long time to calculate.");
    public static string CalculationGivenUp => Say("計算をやめました。絵は、その前に見えていたものです。", "The calculation was cancelled. The picture is the one that was there before.");
    public static string CalculatingInFull => Say("計算しています…　Escキーで戻ると、やめられます。", "Calculating… Press Esc to go back, where you can cancel.");
    public static string EditsStay => Say("編集は作品に残っています。次に編集すると、絵にも入ります。", "Your edits are still in the project. The next edit will bring them into the picture.");
    public static string StartHint => Say("PMMファイルを開くと、ここに表示します。この窓へファイルをドラッグしても開けます。", "Open a PMM file and it is shown here. You can also drop a file onto this window.");
    public static Wording WithoutMmd { get; } = new(
        "MMDのフォルダーが分からないため、見つからないファイルがあるかもしれません。メニューの「設定」の「MMDのフォルダー」で選べます。",
        "The folder of MMD is not known, so some files may not be found. You can choose it in the menu \"settings\" with \"MMD folder\".");
    public static string NothingToMeasure => Say("再生する動きがないため、測れません。", "There is no motion to play, so nothing can be measured.");
    public static string StillToSave => Say("保存していない変更は残っています。「ファイル」の「上書き保存」か「名前を付けて保存」で保存できます。", "Your unsaved changes are still there. You can save them with \"save\" or \"save as\" in the menu \"file\".");
    public static string SaferToSaveElsewhere => Say(
        "保存していない変更は残っていますが、最後の編集のために描けなくなったのかもしれません。「ファイル」の「名前を付けて保存」で、別の名前で保存するほうが安全です。前のファイルが、そのまま残ります。",
        "Your unsaved changes are still there, but the last edit may be the reason why nothing can be drawn. It is safer to save under another name with \"save as\" in the menu \"file\". Then the earlier file stays as it is.");
    public static string ChangedWhileSaving => Say("保存しているあいだに、作品が変わりました。その変更は、まだ保存していません。もう一度保存してください。", "The project changed while it was being saved. Those changes are not saved yet. Please save again.");
    public static string NotSavedAtTheEnd => Say("保存していない変更があり、自動保存もできませんでした。", "There were unsaved changes, and the automatic copy could not be saved either.");
    public static string LostAndBack => Say(LostCard + "つなぎ直したので、もう一度再生できます。", LostCard + " It is connected again, so you can play again.");
    public static string Lost => Say(LostCard + "\r\nもう一度ファイルを開くと、つなぎ直します。", LostCard + "\r\nOpen the file again to reconnect.");
    public static string PictureWindowTitle => Say($"絵 - {ProgramName.Shown}", $"picture - {ProgramName.Shown}");
    public static string FullScreenTitle => Say($"全画面 - {ProgramName.Shown}", $"full screen - {ProgramName.Shown}");
    public static string PictureIsFull => Say("絵は、画面いっぱいに出ています。EscキーかAlt＋Enterを押すと、ここに戻ります。", "The picture fills the whole screen. Press Esc or Alt+Enter to bring it back here.");
    private static string LostCard => Say("グラフィックボードとの接続が切れたため、再生を止めました。", "The connection to the graphics card was lost, so playing was stopped.");

    // Its parts, with the names that they have in MMD
    public static string CurvePanel => Say("補間曲線操作", "interpolation curve");
    public static string ModelPanel => Say("モデル操作", "model manipulation");
    public static string CameraPanel => Say("カメラ操作", "camera");
    public static string LightPanel => Say("照明操作", "light manipulation");
    public static string ShadowPanel => Say("セルフ影操作", "self shadow manipulation");
    public static string AccessoryPanel => Say("アクセサリ操作", "accessory manipulation");
    public static string BonePanel => Say("ボーン操作", "bone manipulation");
    public static string MorphPanel => Say("表情操作", "facial manipulation");
    public static string ViewPanel => Say("視点操作", "view");
    public static string UndoPanel => Say("ボーン・フレーム操作", "bone/frame manipulation");
    public static string FramePanel => Say("フレーム操作", "frame manipulation");
    public static string TimelineName => Say("タイムライン", "timeline");
    public static string WidthGripName => Say("タイムラインの右端", "right edge of the timeline");
    public static string RowScrollName => Say("タイムラインの上下", "scroll the timeline up and down");
    public static string FrameScrollName => Say("タイムラインの左右", "scroll the timeline left and right");
    public static string RangeMark => Say("～", "-");
    public static string RangeTargetName => Say("範囲選択の対象", "target of the range selection");
    public static string RangeFirstName => Say("範囲の最初のフレーム", "first frame of the range");
    public static string RangeLastName => Say("範囲の最後のフレーム", "last frame of the range");
    public static string CameraMode => Say("ｶﾒﾗ･照明･ｱｸｾｻﾘ", "camera/light/accessory");
    public static string ToCamera => Say("カメラ編", "To camera");
    public static string ToModels => Say("モデル編", "To model");
    public static string FineShadowButton => Say("美　影", "Fshadow");
    public static string InformationButton => Say("情　報", "info");
    public static string EnergyButton => Say("省エネ", "low pow");
    public static string AxesButton => Say("座標軸", "axis");
    public static string FrameName => Say("今のフレーム", "current frame");
    public static string FrameTip => Say("見たいフレームの番号を入れて、Enterキーを押します", "Type the number of a frame and press Enter");
    public static string FirstFrameTip => Say("最初のフレームへ", "To the first frame");
    public static string LastFrameTip => Say("最後のキーへ", "To the last key");
    public static string KeyBeforeTip => Say("前のキーへ（Ctrl＋←）", "To the previous key (Ctrl+Left)");
    public static string NextKeyTip => Say("次のキーへ（Ctrl＋→）", "To the next key (Ctrl+Right)");
    public static string PreviousFrameTip => Say("1つ前のフレームへ（←）", "One frame back (Left)");
    public static string NextFrameTip => Say("1つ次のフレームへ（→）", "One frame forward (Right)");
    public static string KeptName => Say("覚えたフレーム", "remembered frame");
    public static string KeepTip => Say("今のフレームを覚えます", "Remember the current frame");
    public static string GoTip => Say("覚えたフレームへ行きます（Gキー）", "Go to the remembered frame (G key)");
    public static string ZoomMarkName => Say("拡大縮小", "zoom");
    public static string SlideMarkName => Say("移動", "move");
    public static string ZoomMarkTip => Say(
        $"上下に引くと、視点が近づくか、遠ざかります{Break}Shiftキーを押しながら引くと背景AVI、Ctrlキーなら背景画像の大きさが変わります",
        $"Drag up or down to bring the view nearer or farther{Break}With Shift the background AVI changes its size, with Ctrl the background picture");
    public static string SlideMarkTip => Say($"引いた方へ、視点が移動します{Break}Shiftキーを押しながら引くと背景AVI、Ctrlキーなら背景画像が移動します", $"Drag to move the view that way{Break}With Shift the background AVI moves, with Ctrl the background picture");
    public static string PhysicsMenuName => Say("物理演算", "physical operation");

    // Dialogs
    public static string ProjectFilter => Say("MMDのプロジェクト（*.pmm）|*.pmm", "MMD projects (*.pmm)|*.pmm");
    public static string OpenTitle => Say("PMMファイルを開く", "open a PMM file");
    public static string SaveTitle => Say("名前を付けて保存", "save as");
    public static string SaveButton => Say("保存", "Save");
    public static string DiscardButton => Say("保存しない", "Don't save");
    public static string CancelButton => Say("やめる", "Cancel");
    public static string RestoreButton => Say("戻す", "Restore");
    public static string DeleteButton => Say("消す", "Delete");
    public static string LaterButton => Say("後で", "Later");
    public static string OverwriteButton => Say("上書きする", "Overwrite");
    public static string OpenBackupButton => Say("前の版を開く", "Open the earlier version");
    public static string LostWorkFound => Say("前回、保存しないまま終わった作品か、モデルの変更があります。", "A project or changes of models were not saved the last time.");

    public static string AboutPhysics => Say(
        "MMDの物理演算に合わせて作られた物理エンジン「mmd2gltf-cs-physics」（MITライセンス）を使っています。くわしくは、一緒に入っている「THIRD-PARTY-NOTICES.md」をご覧ください。",
        "This program uses the physics engine \"mmd2gltf-cs-physics\" (MIT License), which was made to match the physics of MMD. See the enclosed file \"THIRD-PARTY-NOTICES.md\" for details.");

    /// <summary>That drawing goes on with a slower graphics card; null when it does not.</summary>
    public static Wording? SlowCard(Gpu gpu) => gpu.PassedOver is not { } fast ? null : new(
        $"グラフィックボード「{fast.Name}」を使えないため、「{gpu.AdapterName}」で描いています。動きが遅いかもしれません。作品を保存してから、このプログラムを起動し直すと、直ることがあります。"
            + (fast.Code == 0 ? "" : $"（番号 0x{fast.Code:X8}）"),
        $"The graphics card \"{fast.Name}\" cannot be used, so \"{gpu.AdapterName}\" draws the picture. It may be slow. Saving the project and starting this program again may help."
            + (fast.Code == 0 ? "" : $" (number 0x{fast.Code:X8})"));

    public static string AboutEffects => Say(
        $"{ProgramName.Shown}は、MikuMikuEffect（MME）用のエフェクトと割り当て（.emm）を、自分で読み込んで描きます。MME本体は使っていません。",
        $"{ProgramName.Shown} reads effects and assignments (.emm) for MikuMikuEffect (MME) and draws them by itself. MME is not used.");

    public static string AboutProgram(string? version) => Say(
        $"バージョン {version}{Environment.NewLine}{Environment.NewLine}MikuMikuDance（MMD）の作品を開き、再生し、編集して保存する、MMDとは別のプログラムです。MMDの公式のものではありません。",
        $"Version {version}{Environment.NewLine}{Environment.NewLine}Opens, plays, edits and saves projects of MikuMikuDance (MMD). It is a separate program and not an official product of MMD.");

    public static string TitleOf(string project, bool isUnsaved) => $"{(isUnsaved ? "*" : "")}{project} - {ProgramName.Shown}";

    /// <param name="row">Its name in the timeline.</param>
    public static Wording Registering(Wording row) => Wording.Of(() => Say($"{row}の登録", $"register {row}"));

    public static string UndoTip(string? step) => Say(step is null ? "元に戻す（Ctrl＋Z）" : $"元に戻す: {step}（Ctrl＋Z）", step is null ? "undo (Ctrl+Z)" : $"undo: {step} (Ctrl+Z)");

    public static string RedoTip(string? step) => Say(step is null ? "やり直し（Ctrl＋Y）" : $"やり直し: {step}（Ctrl＋Y）", step is null ? "redo (Ctrl+Y)" : $"redo: {step} (Ctrl+Y)");

    public static string FoldTip(string panel) => Say($"{panel}をたたむ、開く", $"fold or unfold {panel}");

    public static Wording IsOpening(string name) => Wording.Of(() => Say($"「{name}」を開いています。初めて使うエフェクトがあると、数分かかることがあります。", $"Opening \"{name}\". With effects that are used for the first time this can take several minutes."));

    public static string NotOpened(string name, string? error) => Say($"「{name}」を開けませんでした。{error}", $"\"{name}\" could not be opened. {Details(error)}");

    public static string OpeningStopped(string name) => Say($"「{name}」を開くのをやめました。", $"Opening \"{name}\" was cancelled.");

    public static string NotOpenedForLostWork(string name) => Say($"自動保存した作品を戻したので、「{name}」は開いていません。", $"The automatic copy was restored, so \"{name}\" was not opened.");

    public static string FolderNotKept(string problem) => Say($"MMDのフォルダーを保存できませんでした。次に起動したときに、もう一度選んでください。{problem}", $"The MMD folder could not be saved. Please choose it again the next time you start the program. {Details(problem)}");

    public static string CannotDraw(string name, string error) => Say(
        $"「{name}」を描けなくなったため、閉じました。{Environment.NewLine}{error}{Environment.NewLine}ほかのファイルは開けます。",
        $"\"{name}\" could not be drawn any more and was closed.{Environment.NewLine}{Details(error)}{Environment.NewLine}Other files can still be opened.");

    public static string CannotDrawAnyMore(string error) => Say(
        $"絵を描けなくなりました。{Environment.NewLine}{error}{Environment.NewLine}この窓を閉じて、もう一度起動してください。",
        $"Nothing can be drawn any more.{Environment.NewLine}{Details(error)}{Environment.NewLine}Please close this window and start the program again.");

    private static string Lines(IEnumerable<string> lines) => string.Concat(lines.Select(line => Environment.NewLine + Dot + line));

    private static string Dot => Say("・", "- ");

    /// <summary>For the English texts.</summary>
    private static string TimeOf(DateTime time) => time.ToString("MMMM d, H:mm", System.Globalization.CultureInfo.InvariantCulture);

    public static string AskSave(string project, bool isRestored) => Say(
        isRestored
        ? $"「{project}」は、自動保存から戻した作品で、まだ保存していません。保存しますか？{Environment.NewLine}{Environment.NewLine}「保存しない」を選ぶと、自動保存したものも消えます。元に戻せません。"
        : $"「{project}」に、保存していない変更があります。保存しますか？",
        isRestored
        ? $"\"{project}\" was restored from an automatic copy and is not saved yet. Save it?{Environment.NewLine}{Environment.NewLine}If you choose \"{DiscardButton}\", the automatic copy is deleted too. This cannot be undone."
        : $"\"{project}\" has unsaved changes. Save them?");

    public static string AskLostWork(LostWork work) => Say(
        $"{(work.File is null ? "まだ名前のない作品" : $"「{work.File}」")}{Environment.NewLine}{work.Time:M月d日 H時m分}に自動保存したものです。{Environment.NewLine}{Environment.NewLine}"
        + "「戻す」を選ぶと、開いて続きから編集できます。元のファイルは、保存するまで変わりません。「消す」を選ぶと、元に戻せません。",
        $"{(work.File is null ? "A project without a name" : $"\"{work.File}\"")}{Environment.NewLine}Saved automatically on {TimeOf(work.Time)}.{Environment.NewLine}{Environment.NewLine}"
        + $"With \"{RestoreButton}\" you can open it and go on editing. The original file does not change until you save. \"{DeleteButton}\" cannot be undone.");

    public static string AskOverwriting(IEnumerable<string> losses) => Say(
        $"上書きすると、次のものが失われるか、変わります。{Lines(losses)}{Environment.NewLine}{Environment.NewLine}別の名前で保存すれば、元のファイルは残ります。上書きしますか？",
        $"Overwriting will lose or change the following.{Lines(losses)}{Environment.NewLine}{Environment.NewLine}If you save under another name, the original file stays. Overwrite it?");

    public static string AskOverwritingOther(string name) => Say($"名前の終わり（拡張子）を種類に合わせると「{name}」になりますが、そのファイルはもうあります。上書きしますか？", $"With the ending for this type the name becomes \"{name}\", and that file already exists. Overwrite it?");

    public static string AskOverwritingOutside(string? error) => Say($"{error}{Environment.NewLine}{Environment.NewLine}上書きしますか？", $"{error}{Environment.NewLine}{Environment.NewLine}Overwrite it?");

    public static string AskOverwritingNewer(string file, DateTime time) => Say(
        $"「{file}」は、{time:M月d日 H時m分}の自動保存より後に書き換えられています。上書きすると、その変更が失われます。上書きしますか？",
        $"\"{file}\" was changed after the automatic copy of {TimeOf(time)}. Overwriting will lose those changes. Overwrite it?");

    public static string AskBackup(string file) => Say($"「{file}」がありません。保存の途中で止まったようです。1つ前の版（.bak）が残っています。それを開きますか？", $"\"{file}\" is missing. Saving seems to have been interrupted. The earlier version (.bak) is still there. Open it?");
}
