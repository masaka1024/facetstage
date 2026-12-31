using System.ComponentModel;
using FacetStage.Formats;
using static FacetStage.Edit.Speech;

namespace FacetStage.Edit;

/// <summary>What saving says to the user, in one place like the texts of the window, which this part cannot see.</summary>
internal static class SaveTexts
{
    private static string Again => Say("もう一度保存してください。", "Please save again.");

    public static string IsFolder => Say("同じ名前のフォルダーがあります。別の名前にしてください。", "There is a folder with the same name. Please choose another name.");
    public static string NoFolder => Say("保存先のフォルダーがありません。名前を付けて、別の場所に保存してください。", "The folder to save in does not exist. Please save somewhere else with a name.");
    public static string TooLong => Say("ファイルの名前が長すぎます。短くしてください。", "The file name is too long. Please make it shorter.");
    public static string ReadOnly => Say("読み取り専用のファイルです。ファイルのプロパティで「読み取り専用」を外すか、別の名前で保存してください。", "The file is read-only. Please switch off \"read-only\" in its properties, or save under another name.");
    public static string CameMeanwhile => Say("名前を選んだ後に、別のプログラムが同じ名前のファイルを作りました。もう一度保存して、名前を選び直してください。", "After you chose the name, another program made a file with the same name. Please save again and choose a name once more.");
    public static string BadPlace => Say("ファイルの名前か場所が正しくありません。別の名前にしてください。", "The name or the place of the file is not correct. Please choose another name.");
    public static string IsList => Say("この名前は、エフェクトの割り当て（.emm）に使います。別の名前にしてください。", "This name is needed for the effect assignment (.emm). Please choose another name.");
    public static string Differs => Say("書いたファイルを読み直すと、元の作品と違いました。ディスクが壊れているおそれがあります。別の場所に保存してください。", "When the written file was read again, it differed from the project. The disk may be damaged. Please save somewhere else.");
    public static string FileDiffers => Say("書いたファイルを読み直すと、書いた物と違いました。ディスクが壊れているおそれがあります。別の場所に保存してください。", "When the written file was read again, it differed from what was written. The disk may be damaged. Please save somewhere else.");
    public static string OldFormat => Say("この作品は、古いMMDの形式です。上書きするとMMD 9の形式になり、それより古いMMDでは開けなくなります。", "This project has the format of an old MMD. Overwriting it makes it the format of MMD 9, which older versions of MMD cannot open.");

    private static string OldStays => Say("前のファイルは、そのまま残っています。", " The earlier file is still there, unchanged.");

    public static string OldIsBackup(string backup) => Say($"前のファイルは「{backup}」という名前で残っています。名前から「.bak」を取ると、元に戻せます。", $"The earlier file is kept as \"{backup}\". Remove \".bak\" from the name to go back to it.");

    public static string NotSaved(string path, Exception error, bool isOldThere) => Say($"「{path}」を保存できませんでした。{Reason(error, path)}{(isOldThere ? OldStays : "")}", $"\"{path}\" could not be saved. {Reason(error, path)}{(isOldThere ? OldStays : "")}");

    public static string EffectsNotSaved(string path, Exception error) => Say($"作品は保存しましたが、エフェクトの割り当て「{path}」を保存できませんでした。{Reason(error, path)}", $"The project was saved, but the effect assignment \"{path}\" could not be saved. {Reason(error, path)}");

    public static string AutoSaveFailed(Exception error) => Say($"自動保存ができませんでした。{Reason(error, "")}", $"The automatic copy could not be saved. {Reason(error, "")}");

    public static string ChangedOutside(string path) => Say($"「{path}」は、この作品を開いた後に、別のプログラムが書き換えています。まだ保存していません。", $"Another program has changed \"{path}\" since this project was opened. Nothing is saved yet.");

    public static string ListNotRead(string path) => Say($"エフェクトの割り当て「{path}」は、この作品では読み込んでいないので、変えずに残しました。", $"The effect assignment \"{path}\" was not read by this project, so it was left as it is.");

    public static string ListOfAnother(string backup) => Say($"前にあった作品のエフェクトの割り当ては、この作品には使わないので、「{backup}」として残しました。", $"The effect assignment of the project that was there before is not used by this one. It was kept as \"{backup}\".");

    /// <param name="where">In what the places stand.</param>
    /// <param name="places">Where the files were found.</param>
    public static string PlacesKept(string where, IReadOnlyList<string> places) => Say(
        $"次のファイルは、場所の名前にMMDのファイルに書けない文字があるか、長すぎます（{Few(places.Select(p => $"「{p}」"))}）。そのため、{where}には、元からあった場所のまま保存しました。"
        + "編集と保存は、このまま続けられます。開き直したときやMMDで見つからなくなったら、名前が短く、日本語か英数字だけのフォルダーへ移してください。",
        $"The places of these files have letters that cannot be written into files of MMD, or are too long: {Few(places.Select(p => $"\"{p}\""))}. So {where} was saved with the places that were there before. "
        + "You can go on editing and saving. If they are not found when you open it again or in MMD, please move them to a folder with a short name in Japanese or plain letters and digits.");

    /// <summary>Said when the list is there: it has the name of the project.</summary>
    public static string Damaged(IReadOnlyList<string> lines) => Say(
        $"モデルやアクセサリの番号が変わりました。エフェクトの割り当てに、文字が壊れていて番号を直せない行があるので、先頭に「;」を付けて、働かないようにして残しました（{Few(lines.Select(l => $"「{l}」"))}）。"
        + "必要な行なら、作品を閉じ、作品と同じ名前の「.emm」のファイルをメモ帳で開いて、文字と番号を直し、先頭の「;」を消してください。",
        $"The numbers of models or accessories have changed. Some lines of the effect assignment have damaged letters, so their numbers cannot be corrected. They were kept with \";\" in front, so that they do nothing: {Few(lines.Select(l => $"\"{l}\""))}. "
        + "If you need them, close the project, open the \".emm\" file with the name of the project in Notepad, correct the letters and the number and remove the \";\".");

    public static string EffectsOfNothing(IReadOnlyList<EmmObject> objects) => Say(
        $"作品にない物のエフェクトの割り当ては、入れませんでした（{Few(objects.Select(o => $"{o.Id}「{o.File}」"))}）。",
        $"Effect assignments of objects that are not in the project were left out: {Few(objects.Select(o => $"{o.Id} \"{o.File}\""))}.");

    public static string OldNumbers(IReadOnlyList<string> lines) => Say(
        $"モデルやアクセサリの番号が変わりました。エフェクトの割り当てには、FacetStageに分からない行があり、前の番号のまま残しています（{Few(lines.Select(l => $"「{l}」"))}）。",
        $"The numbers of models or accessories have changed. The effect assignment has lines that FacetStage does not know. They were kept with the old numbers: {Few(lines.Select(l => $"\"{l}\""))}.");

    public static string SwitchedOff(IReadOnlyList<string> lines) => Say(
        $"エフェクトの割り当ての、これまで働いていなかった行が、別の物に働いてしまうので、先頭に「;」を付けて残しました（{Few(lines.Select(l => $"「{l}」"))}）。",
        $"Some lines of the effect assignment did nothing until now and would begin to work on another object. They were kept with \";\" in front: {Few(lines.Select(l => $"\"{l}\""))}.");

    /// <summary>The number of Windows in an error; 0 when it has none.</summary>
    public static int CodeOf(Exception error) => (error.HResult & 0xFFFF0000) == 0x80070000 ? error.HResult & 0xFFFF : 0;

    /// <summary>What is wrong and, where possible, what to do. <see cref="FileProblem"/> says it for reading.</summary>
    internal static string Reason(Exception error, string path)
    {
        var code = CodeOf(error);
        switch (code)
        {
            case 39 or 112:
                return Say("ディスクの空きが足りません。空きを増やしてから、", "There is not enough space on the disk. Please make room first. ") + Again;
            case 32 or 33:
                return Say("別のプログラムが使用中です。そのプログラムを閉じてから、", "The file is in use by another program. Please close that first. ") + Again;
            case 1175:
                return Say(
                    $"前の版を残す「{path}{SafeFile.BackupEnding}」を書き換えられません。読み取り専用なら、プロパティで「読み取り専用」を外してください。別のプログラムが使用中なら、閉じてください。そのあと、{Again}",
                    $"\"{path}{SafeFile.BackupEnding}\", which keeps the earlier version, cannot be changed. If it is read-only, please switch that off in its properties. If another program is using it, please close that. {Again}");
            case 1176 or 1177:
                return Say("Windowsがファイルを置き換えられませんでした。", "Windows could not replace the file. ") + Again;
            case 5:
                return Say("書き込む権限がありません。別の場所に保存してください。", "You have no permission to write there. Please save somewhere else.");
            case 19:
                return Say("書き込みが禁止されたディスクです。別の場所に保存してください。", "The disk is write-protected. Please save somewhere else.");
            case 2 or 3:
                return NoFolder;

            // The ways in which a drive or a server can be gone, as in FileProblem.
            case 15 or 21 or 51 or 53 or 54 or 55 or 59 or 64 or 67 or 121 or 433 or 1167 or 1231:
                return Say("ドライブやネットワークにつながりません。つながっていることを確かめてから、", "The drive or the network cannot be reached. Please make sure that it is connected. ") + Again;
            case 23 or 29 or 1117 or 1392 or 1393:
                return Say("ディスクに書き込めません。ディスクが壊れているおそれがあります。別の場所に保存してください。", "The disk cannot be written. It may be damaged. Please save somewhere else.");
            case 206:
                return TooLong;
            case 123:
                return BadPlace;
        }

        if (code == 0 && IsOurs(error))
        {
            // Our own.
            return Details(error.Message);
        }

        if (error is ArgumentException or NotSupportedException)
        {
            return BadPlace;
        }

        return OfWindows(new Win32Exception(code).Message, code);
    }

    /// <param name="text">What Windows says to this number, in its own language.</param>
    internal static string OfWindows(string text, int code) => Say(
        code == 0 || FileProblem.IsEnglish(text) ? $"Windowsが書き込みに失敗しました（番号 {code}）。" : $"{text}（番号 {code}）",
        code == 0 ? $"Windows could not write (number {code})." : $"{Details(text)} (number {code})");

    private static string Few(IEnumerable<string> items)
    {
        const int most = 3;
        var all = items.ToArray();
        return string.Join(Say("、", ", "), all.Take(most)) + (all.Length > most ? Say($"など {all.Length} 個", $" and others ({all.Length} in all)") : "");
    }
}
