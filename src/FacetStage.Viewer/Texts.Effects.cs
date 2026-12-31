using FacetStage.Edit;
using FacetStage.Render;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>The windows of MMEffect. What is in the first one has the names that MME has there.</content>
internal static partial class Texts
{
    // Steps of undo
    public static Wording AssigningEffect { get; } = new("エフェクトの割り当て", "assign effect");
    public static Wording RemovingEffect { get; } = new("エフェクトの解除", "remove effect");
    public static Wording HidingEffect { get; } = new("エフェクト割当の非表示", "hide effect");
    public static Wording ShowingEffect { get; } = new("エフェクト割当の表示", "show effect");
    public static Wording ResettingEffect { get; } = new("エフェクトのリセット", "reset effects");
    public static Wording LoadingAssignment { get; } = new("エフェクトの設定を読込", "load effect settings");
    public static Wording LoadingObjectEffects { get; } = new("モデル単位で設定読込", "load settings for one model");

    // The window
    public static string EffectsTitle => Say("エフェクトファイル割り当て", "effect file mapping");
    public const string MainTarget = "Main Render Target", ObjectColumn = "Object", EffectColumn = "Effect File";
    public static string SelectedGroup => Say("選択項目の一括操作", "selected items");
    public static string UpdateButton => Say("更新", "update");
    public static string AboutRowName => Say("選んだ行の説明", "about the selected row");
    public const string DefaultRow = "(default)", NoEffect = "(none)";
    public static string ChooseEffectButton => Say("ファイル選択", "choose file");
    public static string RemoveEffectButton => Say("解除", "remove");
    public static string ToggleEffectButton => Say("非表示/表示", "hide/show");
    public static string EffectFileMenu => Say("ファイル(&F)", "file(&F)");
    public static string EffectEditMenu => Say("編集(&E)", "edit(&E)");
    public static string LoadAssignmentItem => Say("設定を読込(&O)", "load settings(&O)");
    public static string SaveAssignmentItem => Say("設定を保存(&S)", "save settings(&S)");
    public static string LoadObjectItem => Say("モデル単位で設定読込(&M)", "load settings for one model(&M)");
    public static string SaveObjectItem => Say("モデル単位で設定保存(&N)", "save settings for one model(&N)");
    public static string CloseItem => Say("閉じる(&C)", "close(&C)");
    public static string ChooseEffectItem => Say("ファイル選択(&F)", "choose file(&F)");
    public static string RemoveEffectItem => Say("解除(&N)", "remove(&N)");
    public static string ToggleEffectItem => Say("非表示/表示(&H)", "hide/show(&H)");
    public static string ResetEffectItem => Say("default設定でリセット(&R)", "reset to default(&R)");
    public static string ExpandItem => Say("サブセット展開(&E)", "expand subsets(&E)");
    public static string CannotUseMark => Say("【使えません】", "[cannot be used]");
    public static string KeptMark => Say("【前の物で表示中】", "[earlier version shown]");
    public static string MaterialMark => Say("【材質に使えない物】", "[not for materials]");

    public static string EffectsAreOff => Say("「エフェクト使用」がオフなので、エフェクトは絵に出ていません。オフスクリーンのタブも出ません。", "\"Enable Effect\" is off, so no effects are in the picture and there are no offscreen tabs.");
    public static string NoProjectForEffects => Say("作品がありません。", "There is no project.");

    // Files
    public static string ChooseEffectTitle => Say("エフェクトファイルの選択", "choose an effect file");
    public static string EffectFilter => Say("エフェクト（*.fx;*.fxsub;*.fxm）|*.fx;*.fxsub;*.fxm|すべてのファイル（*.*）|*.*", "effects (*.fx;*.fxsub;*.fxm)|*.fx;*.fxsub;*.fxm|all files (*.*)|*.*");
    public static string LoadAssignmentTitle => Say("設定を読込", "load settings");
    public static string SaveAssignmentTitle => Say("設定を保存", "save settings");
    public static string AssignmentFilter => Say("エフェクトの割り当て（*.emm）|*.emm", "effect assignments (*.emm)|*.emm");
    public static string LoadObjectTitle => Say("モデル単位で設定読込", "load settings for one model");
    public static string SaveObjectTitle => Say("モデル単位で設定保存", "save settings for one model");
    public static string ObjectEffectsFilter => Say("モデル単位のエフェクトの割り当て（*.emd）|*.emd", "effect assignments of one model (*.emd)|*.emd");

    // The log
    public static string EffectLogTitle => Say("エフェクトのログ", "effect log");
    public static string TimeColumn => Say("時刻", "time");
    public static string FileColumn => Say("ファイル", "file");
    public static string LineColumn => Say("行", "line");
    public static string ReasonColumn => Say("理由", "reason");
    public static string CopyLogButton => Say("コピー", "copy");
    public static string ClearLogButton => Say("消去", "clear");
    public static string NothingInLog => Say("エフェクトの警告とエラーは、まだありません。", "There are no warnings or errors of effects yet.");
    public static string AboutEntryName => Say("選んだ行の全文", "whole text of the selected row");

    public static string ClipboardInUse => Say("ほかのプログラムがクリップボードを使っているので、コピーできませんでした。もう一度押してください。", "Another program is using the clipboard, so nothing was copied. Please try again.");

    public static string TabHasGone(string tab, bool usesEffects) => Say(
        usesEffects
        ? $"タブ「{tab}」は、それを作るエフェクトが使われなくなったので、なくなりました。Mainを表示しています。"
        : $"「エフェクト使用」がオフになったので、タブ「{tab}」はなくなりました。Mainを表示しています。",
        usesEffects
        ? $"The tab \"{tab}\" is gone, as the effect that makes it is not used any more. Main is shown."
        : $"\"Enable Effect\" was switched off, so the tab \"{tab}\" is gone. Main is shown.");

    /// <summary>A model that is there twice.</summary>
    /// <param name="number">That which it has in the .emm.</param>
    public static string RowOfSeveral(string name, int number) => $"{name} ({number})";

    /// <summary>As MME writes it.</summary>
    public static string MaterialRow(int number, string name, bool isLast) => $"  {(isLast ? '`' : '|')}-- {number}: {name}";

    public static string OlderIsShown(string reason) => Say($"今のファイルは使えないので、前の物で描いています。{Environment.NewLine}{reason}", $"The present file cannot be used, so the earlier version is drawn.{Environment.NewLine}{Details(reason)}");

    /// <summary>Below an object whose materials are not to be seen.</summary>
    public static string OfMaterial(int number, string? file, string reason) => Say($"材質{number}: {file}{Environment.NewLine}{reason}", $"material {number}: {file}{Environment.NewLine}{Details(reason)}");

    public static string MaterialWithoutName(int number) => Say($"材質{number}", $"material {number}");

    public static string TimesInLog(string reason, int count) => Say(count > 1 ? $"{reason}（{count}回）" : reason, count > 1 ? $"{Details(reason)} ({count} times)" : Details(reason));

    /// <summary>For the clipboard, one entry in a line, with tabs between the parts.</summary>
    public static string LogLine(EffectLogEntry entry) =>
        string.Join('\t', $"{entry.Time:yyyy-MM-dd HH:mm:ss}", entry.Note.File, LineOf(entry.Note), InOneLine(TimesInLog(entry.Note.Reason, entry.Count)));

    public static string LineOf(EffectNote note) => note.Line > 0 ? $"{note.Line}" : "";

    public static string InOneLine(string text) => string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));
}
