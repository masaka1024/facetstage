using System.Globalization;
using static FacetStage.Edit.Speech;

namespace FacetStage.Edit;

/// <summary>What loading and saving a motion or a pose says to the user, in one place like the texts of the window, which this part cannot see.</summary>
internal static class MotionTexts
{
    /// <summary>More nobody reads.</summary>
    private const int NamesAtMost = 12;

    public static string Bone => Say("ボーン", "bones");
    public static string Morph => Say("表情", "facial expressions");
    public static string Ik => Say("IK", "IK");

    public static string CameraToModel => Say("このファイルは、カメラと照明のモーションデータです。モデルには読み込めません。カメラ編にしてから読み込んでください。", "This file is motion data for the camera and the light. It cannot be loaded into a model. Please go to the camera mode first.");
    public static string ModelToCamera => Say(
        "このファイルは、モデルのモーションデータです。カメラ編では読み込めません。モデル編にして、モデルを選んでから読み込んでください。",
        "This file is motion data for a model. It cannot be loaded in the camera mode. Please go to the model mode and choose a model first.");
    public static string NoKeys => Say("このファイルには、キーがありません。何も読み込みませんでした。", "This file has no keys. Nothing was loaded.");
    public static string NoPose => Say("このファイルには、ボーンがありません。何も読み込みませんでした。", "This file has no bones. Nothing was loaded.");
    public static string NoKeySelected => Say("先に、保存するキーを選んでください。何も保存しませんでした。", "Please select the keys to save first. Nothing was saved.");
    public static string NoBoneSelected => Say("先に、保存するボーンを選んでください。何も保存しませんでした。", "Please select the bones to save first. Nothing was saved.");
    public static string MorphsOfPose => Say("ポーズに表情が入っていますが、MMDと同じように、表情は変えていません。", "The pose has facial expressions, but, as in MMD, the facial expressions were not changed.");

    public static string TooFar(long frame) => Say($"読み込むキーが、フレーム {KeyEdits.LastFrame:N0} より後（{frame:N0}）になります。何も読み込みませんでした。", $"A key would be at frame {frame:N0}, after the last possible frame {KeyEdits.LastFrame:N0}. Nothing was loaded.");

    public static string TooLargeToSave(long bytes, int limit) => Say(
        $"選んだキーが多すぎます。ファイルが約{Math.Ceiling(bytes / 1024.0 / 1024):N0} MBになり、読み込めるのは{limit / 1024 / 1024} MBまでです。フレームかボーンで分けて、選んで保存してください。何も保存しませんでした。",
        $"Too many keys are selected. The file would have about {Math.Ceiling(bytes / 1024.0 / 1024):N0} MB, but only {limit / 1024 / 1024} MB can be loaded. Please divide the frames or bones and save them separately. Nothing was saved.");

    /// <param name="kind">One of the three above.</param>
    public static string Missing(string kind, IReadOnlyList<string> names) => Say($"このモデルにない{kind}が{names.Count}個あり、読み込みませんでした（{Few(names)}）。", $"This model does not have these {kind}, so {names.Count} were not loaded: {Few(names)}.");

    public static string NothingFits(IReadOnlyList<string> names) => Say($"このモデルに、同じ名前の物が1つもありません（{Few(names)}）。何も読み込みませんでした。", $"This model has nothing with the same names ({Few(names)}). Nothing was loaded.");

    public static string LettersLost(IReadOnlyList<string> names) => Say(
        $"次の名前には、このファイルに書けない文字があるので、その文字を「?」か、似た文字にして保存します。ほかのプログラムでは、見つからないことがあります（{Few(names)}）。",
        $"These names have letters that cannot be written into this file. They are saved with \"?\" or a similar letter instead, and other programs may not find them: {Few(names)}.");

    /// <param name="names">With the one that is saved in its place.</param>
    public static string AlikeInFile(IReadOnlyList<(string Name, string Other)> names) => Say(
        $"次の名前は、ファイルの中では、ほかの物と同じ名前になるので、保存しません（{Few([.. names.Select(n => $"「{n.Name}」は「{n.Other}」と同じ")])}）。",
        $"These would have the same name as another one within the file, so they are not saved: {Few([.. names.Select(n => $"\"{n.Name}\" is the same as \"{n.Other}\"")])}.");

    /// <param name="names">IKs that are off in the project, and that the file cannot name.</param>
    public static string SwingWithIk(IReadOnlyList<string> names) => Say(
        $"モーションデータを読み込むと、次のIKがオンになり、揺れが変わります（{Few(names)}）。",
        $"When the motion data is loaded, these IKs are on, which changes the swing: {Few(names)}.");

    public static string NoName(int count) => Say($"名前のない物が{count}個あり、保存しません。", count == 1 ? "1 item has no name and is not saved." : $"{count} items have no name and are not saved.");

    public static string OneAxis(IReadOnlyList<string> names) => Say(
        $"次のボーンは、回転の軸が1本に決まっています。モーションデータを読み込むと、回転がその軸に合わせて直されるので、元の動きと変わることがあります（{Few(names)}）。",
        $"These bones turn about one axis only. When the motion data is loaded, their turns are moved onto that axis, so the motion can differ from the original: {Few(names)}.");

    /// <param name="names">The one with the longest move first.</param>
    /// <param name="longest">How long this is.</param>
    public static string OnlyTurnedInMmd(IReadOnlyList<string> names, float longest) => Say(
        $"MMDは、モーションデータを読み込むとき、次のボーンでは回転だけを使い、移動を使いません。そのため、MMDでは、ベイクした動きと違って見えることがあります。使われない移動のいちばん大きい値は {Length(longest)} です（{Few(names)}）。",
        $"When MMD loads this motion data, it only turns the bones below and leaves out how they move, so in MMD the motion can differ from the baked one. The largest move that is left out is {Length(longest)}. The bones: {Few(names)}.");

    private static string Length(float length) => length.ToString("0.###", CultureInfo.InvariantCulture);

    public static string RatherProject => Say("作品（PMM）で渡すと、全部そのまま伝わります。", "When you hand over the project (PMM) instead, everything arrives as it is.");

    private static string Few(IReadOnlyList<string> names) => string.Join(Say("、", ", "), names.Take(NamesAtMost)) + (names.Count > NamesAtMost ? Say($"など、全部で{names.Count}個", $" and others, {names.Count} in all") : "");
}
