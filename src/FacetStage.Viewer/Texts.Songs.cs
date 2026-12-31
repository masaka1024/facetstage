using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>Lips that follow a song, and eyes that blink. The names of the windows and of what is in them are those that MMD has.</content>
internal static partial class Texts
{
    /// <summary>Of a voice, in the list where one is chosen. A file can have a name of any length.</summary>
    private const int LongestVoice = 40;

    // Steps of undo
    public static Wording MovingLips { get; } = new("リップシンク", "lip-sync");
    public static Wording ShiftingLips { get; } = new("リップフレームの時間シフト", "shift mouth frames");
    public static Wording AddingBlinks { get; } = new("まばたきの登録", "register blinking");

    // The windows
    public static string SongTitle => Say("vsqデータ読込", "load vsq data");
    public static string SongFilter => Say("vsqデータ（*.vsq）|*.vsq|すべてのファイル（*.*）|*.*", "vsq data (*.vsq)|*.vsq|all files (*.*)|*.*");
    public static string VoiceTitle => Say("リップシンク", "lip-sync");
    public static string VoiceName => Say("歌の道", "track of the song");
    public static string VoiceNote => Say("この歌には、道が2本以上あります。口の動きに使う道を選んでください。MMDは、いつも1番目の道を使います。", "This song has two or more tracks. Please choose the one for the movement of the mouth. MMD always uses the first.");
    public static string ShiftTitle => Say("シフトするﾌﾚｰﾑ数", "frames to shift");
    public static string ShiftFrames => Say("ﾌﾚｰﾑ数", "frames");
    public static string ShiftNote => Say(
        "マイナスの数で、前へずらします。0にあるフレームは動きません。ちょうど0に来たフレームは、0のフレームと替わります。0より前になるフレームは消えます。",
        "A negative number makes them earlier. Frames at 0 do not move. A frame that arrives exactly at 0 replaces the one there. Frames that would come before 0 are lost.");
    public static string BlinkTitle => Say("まばたき登録", "register blinking");
    public static string BlinkFirst => Say("開始ﾌﾚｰﾑ", "frame from");
    public static string BlinkLast => Say("終了ﾌﾚｰﾑ", "frame to");

    public static string NoMouthInSong => Say("この歌には、口を動かす音がありません。作品は変えていません。", "This song has no sounds that move the mouth. The project was not changed.");
    public static string SameSong => Say("口のフレームは、もうこの歌のとおりです。作品は変えていません。", "The mouth frames already match this song. The project was not changed.");
    public static string NothingToShift => Say("このモデルには、動かすリップのフレームがありません。何も変えませんでした。", "This model has no mouth frames to shift. Nothing was changed.");
    public static string CannotBlink => Say("このモデルには「まばたき」の表情がないので、まばたきを登録できません。作品は変えていません。", "This model has no facial expression \"まばたき\" (blink), so blinking cannot be registered. The project was not changed.");
    public static string NoRoomToBlink => Say("この範囲には、まばたきを付けられる所がありません。何も変えませんでした。", "There is no place for blinking in this range. Nothing was changed.");

    /// <param name="shapes">None of these does the model have.</param>
    public static string NoMouth(IEnumerable<string> shapes) => Say(
        $"このモデルには、口を動かす表情{QuotedAll(shapes)}がないので、リップシンクはできません。作品は変えていません。",
        $"This model has none of the facial expressions that move the mouth ({QuotedAll(shapes)}), so lip-sync is not possible. The project was not changed.");

    public static string PartOfTheMouth(IEnumerable<string> shapes) => Say(
        $"このモデルには、表情{QuotedAll(shapes)}がありません。その分の口の動きは付けず、ほかの口の動きだけを付けました。",
        $"This model does not have these facial expressions: {QuotedAll(shapes)}. Their mouth movements were left out, and only the others were added.");

    /// <param name="shapes">None of these does the model have, and all that the others can do is there already.</param>
    public static string SamePart(IEnumerable<string> shapes) => Say($"{SameSong}このモデルには、表情{QuotedAll(shapes)}がないので、その分の口の動きは付いていません。", $"{SameSong} This model does not have these facial expressions, so their mouth movements are missing: {QuotedAll(shapes)}.");

    /// <summary>What VOCALOID3 and later ones write.</summary>
    public static string NewerSong(string name) => Say(
        $"「{name}」は、VOCALOID3より新しい形の歌（.vsqx、.vpr）なので、使えません。読めるのは、VOCALOID2の形の「.vsq」だけです。「.vsq」で保存し直した歌なら使えます。作品は変えていません。",
        $"\"{name}\" is a song in a format newer than VOCALOID2 (.vsqx, .vpr), which cannot be used. Only \".vsq\", the format of VOCALOID2, can be read. A song that was saved again as \".vsq\" can be used. The project was not changed.");

    /// <param name="number">From 1 on.</param>
    public static string Voice(int number, string name, int notes) => Say(
        $"{number}番目 {(string.IsNullOrWhiteSpace(name) ? "名前なし" : name.Length > LongestVoice ? name[..LongestVoice] + "…" : name)}（音 {notes:N0}個）",
        $"{number}: {(string.IsNullOrWhiteSpace(name) ? "no name" : name.Length > LongestVoice ? name[..LongestVoice] + "…" : name)} ({notes:N0} notes)");

    public static string Blinked(int count) => Say($"{count:N0}回のまばたきを追加しました。", count == 1 ? "1 blink was added." : $"{count:N0} blinks were added.");
}
