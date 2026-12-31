using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>Writing films into files.</content>
internal static partial class Texts
{
    /// <summary>Stands in the name of a film that is not complete.</summary>
    public static string Unfinished => Say("途中", "unfinished");

    public static string FilmEndsBeforeItBegins => Say("開始のフレームが、終了より後になっています。", "The first frame is after the last one.");
    public static string FilmGpuLost => Say("グラフィックボードとの接続が切れたため、書き出しを止めました。", "The connection to the graphics card was lost, so writing was stopped.");
    public static string FilmDiskNearlyFull => Say("ディスクの空きが残り少なくなったため、書き出しを止めました。", "The disk is nearly full, so writing was stopped.");
    public static string FilmLittleSpace => Say("書き出し先のディスクの空きが少なくなっています。足りなくなると、途中で止まります。", "There is little space left on the disk. If it runs out, writing stops on the way.");
    public static string FilmWithoutProject => Say("書き出す作品がありません。", "There is no project to write.");

    // The windows for names
    public static string SaveFilmTitle => Say("動画ファイルに出力", "render to video file");
    public static string SavePictureTitle => Say("画像ファイルに出力", "render to picture file");
    public static string PictureFilter => Say("PNG（*.png）|*.png|BMP（*.bmp）|*.bmp|JPEG（*.jpg）|*.jpg;*.jpeg", "PNG (*.png)|*.png|BMP (*.bmp)|*.bmp|JPEG (*.jpg)|*.jpg;*.jpeg");

    // The window with the settings
    public static string ExportTitle => Say("AVI出力設定", "AVI-out");
    public static string Mp4Title => Say("MP4出力設定", "MP4-out");
    public static string ExportPlace => Say("書き出し先", "output");
    public static string ExportSize => Say("録画サイズ", "video size");
    public static string ExportRate => Say("毎秒の枚数", "frame rate");
    public static string ExportFrames => Say("録画フレーム", "recording frame");
    public static string ExportFirst => Say("開始", "from");
    public static string ExportLast => Say("終了", "to");
    public static string UpTo => Say("～", "-");
    public static string ExportKindName => Say("圧縮の種類", "video compressor");
    public static string Uncompressed => Say("圧縮なし（透明度つき）", "uncompressed (with transparency)");
    public static string NumberedPictures => Say("連番PNG（1枚ずつの画像）", "numbered PNG (one picture each)");
    public static string CodecSettings => Say("設定…", "setting…");
    public static string WithSound => Say("曲（WAV）も入れる", "with the song (WAV)");
    public static string StartExport => Say("書き出す", "Start");

    public static string WithoutAlpha => Say("透明度は入りません。", "Transparency is not included. ");
    /// <param name="problem">What the Japanese window says.</param>
    public static string OddSize(string problem, int width, int height) => Say(problem,
        $"MP4 needs an even width and height. Please change {width} × {height}, for example to {width & ~1} × {height & ~1}, with \"screen size\" in the menu \"view\".");

    public static string SizeDependsOnMotion => Say("大きさは、動きの量で変わります。", "The file size depends on the amount of motion. ");
    public static string SizeDependsOnPictures => Say("大きさは、絵によって大きく変わります。", "The file size depends much on the pictures. ");

    // While it is written, and after that
    public static string ExportRuns => Say("録画中", "recording");
    public static string StopExport => Say("中止", "Stop");
    public static string ExportStops => Say("中止しています…", "Stopping…");
    public static string RemainingUnknown => Say("残り時間: 計算中", "Time left: calculating");
    public static string ExportCancelled => Say("書き出しを中止しました。", "Writing was cancelled.");
    public static string NotExported => Say("動画を書き出せませんでした。", "The video could not be written.");
    public static string BrokenIsDeleted => Say("再生できない動画を消しました。", "The video that could not be played was deleted.");
    public static string KeepButton => Say("残す", "Keep");
    public static string OpenFolderButton => Say("フォルダーを開く", "Open the folder");
    public static string PreparingExport => Say("準備しています（エフェクトの変換など）", "Preparing (converting effects and so on)");
    public static string PicturesTitle => Say("連番PNG出力設定", "numbered PNG-out");
    public static string ReplacedAreGone => Say("前からあって上書きした絵は、消しても元に戻りません。", "Pictures that were overwritten do not come back when you delete these.");
    public static string AskExportAllTheSame => Say("このまま書き出しますか？", "Write it anyway?");
    public static string PictureGivenUp => Say(
        "書き出している間に別の作品を開いたので、書き出しをやめました。ファイルは書かれていません。書き出したい作品を開いて、もう一度書き出してください。",
        "Another project was opened while the picture was being written, so it was cancelled. No file was written. Please open the project that you want and write it again.");
    public static Wording WritingPicture { get; } = new("画像を書き出しています…", "Writing the picture…");
    public static string PictureNotWritten => Say("画像を書き出せませんでした。", "The picture could not be written.");

    /// <param name="endings">In their order in the window.</param>
    public static string FilmFilter(IEnumerable<string> endings) => Say(
        string.Join('|', endings.Select(ending => $"{(ending == ExportQuestion.Mp4Ending ? "MP4" : "AVI")}ファイル（*{ending}）|*{ending}")),
        string.Join('|', endings.Select(ending => $"{(ending == ExportQuestion.Mp4Ending ? "MP4" : "AVI")} files (*{ending})|*{ending}")));

    public static string Mp4Name(Film.Mp4Quality quality) => Say(
        $"MP4（{quality switch { Film.Mp4Quality.Usual => "ふつう", Film.Mp4Quality.High => "きれい", _ => "とてもきれい" }}）",
        $"MP4 ({quality switch { Film.Mp4Quality.Usual => "normal", Film.Mp4Quality.High => "high", _ => "very high" }})");

    /// <param name="letters">Its four letters, as several can have the same name.</param>
    public static string CodecName(string name, string letters) => Say($"{name}（{letters}）", $"{name} ({letters})");

    public static string CodecIsGone(string letters) => Say($"前に使った圧縮（{letters}）が、このPCに見つかりません。「{Uncompressed}」に戻しました。", $"The compressor used before ({letters}) was not found on this PC. It was set back to \"{Uncompressed}\".");

    public static string ExportSizeOf(int width, int height) => Say($"{width} × {height}（作品の出力サイズ）", $"{width} × {height} (screen size of the project)");

    /// <param name="bytes">Null when nobody knows.</param>
    /// <param name="note">About the size.</param>
    public static string ExportFacts(int count, double seconds, long? bytes, string note, bool hasAlpha) => Say(
        $"{count}枚（{seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}秒）" + (bytes is { } size ? $"　できるファイルの大きさ: 約{SizeText(size)}" : "") + Break
        + note + (hasAlpha ? "" : WithoutAlpha),
        $"{count} {(count == 1 ? "picture" : "pictures")} ({seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} seconds)" + (bytes is not null ? $"  File size: about {SizeText(bytes.Value)}" : "") + Break
        + note + (hasAlpha ? "" : WithoutAlpha));

    public static string ExportState(int done, int count, TimeSpan elapsed, TimeSpan? remaining) => Say(
        $"{done} / {count}枚{Break}過ぎた時間: {Clock(elapsed)}{Break}{(remaining is { } left ? $"残り時間: 約{Clock(TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds)))}" : (done == 0 ? PreparingExport : RemainingUnknown))}",
        $"{done} / {count} pictures{Break}Time passed: {Clock(elapsed)}{Break}{(remaining is not null ? $"Time left: about {Clock(TimeSpan.FromSeconds(Math.Ceiling(remaining.Value.TotalSeconds)))}" : (done == 0 ? PreparingExport : RemainingUnknown))}");

    /// <param name="more">So many are not named.</param>
    public static string EffectsAreMissing(IReadOnlyList<string> names, int more) => Say(
        $"使えていないエフェクトがあります。動画にも入りません。{Lines(names)}{(more > 0 ? $"{Break}ほか{more}個" : "")}",
        $"Some effects could not be used. They will not be in the video either.{Lines(names)}{(more > 0 ? $"{Break}and {more} more" : "")}");

    public static string FilmIsWritten(string name, int pictures) => Say($"「{name}」に、{pictures}枚を書き出しました。", $"{Pictures(pictures)} written to \"{name}\".");

    public static string AskKeepingPart(int pictures, int count, bool hasReplaced) => Say(
        $"{count}枚のうち{pictures}枚を書き終えています。そこまでの分を残しますか？{(hasReplaced ? Break + ReplacedAreGone : "")}",
        $"{pictures} of {Pictures(count)} are finished. Keep that part?{(hasReplaced ? Break + ReplacedAreGone : "")}");

    public static string PartIsKept(int pictures, string kept) => Say($"そこまでの{pictures}枚を残しました。{Break}「{kept}」にあります。", $"The part of {Pictures(pictures)} was kept.{Break}It is in \"{kept}\".");

    public static string PartIsNotDeleted(string kept, string problem) => Say($"途中までの分を消せませんでした。「{kept}」にあります。{problem}", $"The unfinished part could not be deleted. It is in \"{kept}\". {Details(problem)}");

    public static string PictureIsWritten(string name, int width, int height) => Say($"「{name}」に書き出しました（{width} × {height}）。", $"Written to \"{name}\" ({width} × {height}).");

    public static string FilmFramesOutside(int largest) => Say($"開始と終了には、0から{largest}までのフレームを指定してください。", $"Please give a first and a last frame from 0 to {largest}.");

    public static string FilmHasBadRate(int most) => Say($"毎秒の枚数は、1から{most}までです。", $"The frame rate must be from 1 to {most}.");

    public static string FilmHasBadSize(int largest) => Say($"絵の大きさは、縦も横も1から{largest}までです。", $"The width and the height of the picture must be from 1 to {largest}.");

    public static string FilmWithoutMemory(int width, int height) => Say(
        $"メモリーが足りないため、{width}×{height}の絵を書き出せません。大きさを小さくするか、ほかのソフトを閉じてから、もう一度試してください。",
        $"There is not enough memory to write pictures of {width}×{height}. Please choose a smaller size, or close other programs and try again.");

    public static string FilmOverProject(string file) => Say($"「{file}」は、この作品が使うファイルです。別の名前にしてください。", $"\"{file}\" is used by this project. Please choose another name.");

    public static string FilmNeedsSpace(long needs, long free) => Say(
        $"書き出し先のディスクの空きが足りないかもしれません。動画は約{Gigabytes(needs)}GBになりますが、空きは{Gigabytes(free)}GBです。",
        $"The disk may not have enough space. The video needs about {Gigabytes(needs)}GB, but only {Gigabytes(free)}GB is free.");

    public static string PicturesAreThere(string first, int count) => Say(
        $"「{first}」{(count > 1 ? $"など{count}個" : "")}が、もうあります。書き出すと、上書きします。",
        count > 1 ? $"\"{first}\" and others, {count} in all, already exist. They will be overwritten." : $"\"{first}\" already exists. It will be overwritten.");

    public static string FilmNotInPlace(string problem, string kept) => Say($"動画は最後まで書けましたが、選んだ名前にできませんでした。{problem}できた動画は「{kept}」にあります。", $"The video is complete, but it could not get the name that you chose. {Details(problem)} It is in \"{kept}\".");

    public static string NameIsTaken(string name) => Say($"書き出しの間に、「{name}」という別のファイルができていました。", $"Another file with the name \"{name}\" appeared while the video was being written.");

    public static string FilmIsBroken(string kept, bool isReadable) => Say(
        $"プログラムの不具合で、書き出しが止まりました。{(isReadable ? $"そこまでの分は「{kept}」にあります。" : FilmIsUnreadable(kept))}",
        $"An error in the program stopped the writing. {(isReadable ? $"What was written until then is in \"{kept}\"." : FilmIsUnreadable(kept))}");

    /// <summary>The last step, which tells other programs what is in the file, has failed.</summary>
    public static string FilmIsUnreadable(string kept) => Say($"ファイルを仕上げる最後の処理もできなかったため、そこまでの動画は再生できません。「{kept}」にあります。", $"The last step that completes the file failed too, so the video cannot be played. It is in \"{kept}\".");

    public static string AskKeepingBroken => Say("再生できないファイルを、それでも残しますか？", "Keep the file although it cannot be played?");

    public static string NotWritten(string file) => Say($"{file}に書き込めませんでした。", $"{file} could not be written.");

    /// <summary>For the English texts.</summary>
    private static string Pictures(int count) => count == 1 ? "1 picture" : $"{count} pictures";

    private static string Clock(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";

    private static string SizeText(long bytes) => bytes >= 1_000_000_000 ? $"{Gigabytes(bytes)}GB" : $"{Math.Max((bytes + 500_000) / 1_000_000, 1)}MB";

    private static string Gigabytes(long bytes) => (bytes / 1e9).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
